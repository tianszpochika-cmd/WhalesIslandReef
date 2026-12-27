"""A09-01 仅在临时目录修改 XML 样本，以进程退出码验收。"""
import csv
import json
import os
import re
from pathlib import Path
import subprocess
import sys
import tempfile
import unittest
import xml.etree.ElementTree as ET

sys.dont_write_bytecode = True
import verify_local as checks


def sample():
    size = str(sum(map(len, checks.FIXTURES.values())))
    root = ET.Element("test-run", testcasecount=size, total=size, passed=size,
                      failed="0", skipped="0", inconclusive="0", result="Passed")
    suite = ET.SubElement(root, "test-suite", result="Passed")
    ET.SubElement(ET.SubElement(suite, "properties"), "property", name="platform", value="EditMode")
    for fixture, methods in checks.FIXTURES.items():
        for name in methods:
            ET.SubElement(suite, "test-case", name=name, fullname=fixture + "." + name,
                          classname=fixture, methodname=name.split("(")[0], result="Passed")
    return root


class TestVerifier(unittest.TestCase):
    def verify(self, data, expected=1):
        with tempfile.TemporaryDirectory() as tmp:
            path = Path(tmp) / "test.xml"
            path.write_bytes(data if isinstance(data, bytes) else ET.tostring(data))
            result = subprocess.run([sys.executable, checks.__file__, "report", "--xml", path],
                                    env=dict(os.environ, TEMP=tmp, TMP=tmp, TMPDIR=tmp), cwd=tmp,
                                    stdout=subprocess.PIPE, stderr=subprocess.STDOUT)
            self.assertEqual(result.returncode, expected, result.stdout)
            self.assertIn(b'"result": "failed"' if expected else b'"result": "passed"', result.stdout)

    def test_original_names_and_complete(self):
        baseline = checks.ROOT / "docs/plan/a/evidence/2026-12-26/EditMode-summary.csv"
        with baseline.open(encoding="utf-8-sig", newline="") as stream:
            self.assertCountEqual([row["case"] for row in csv.DictReader(stream)],
                                  [checks.FIXTURE + "." + name for name in checks.ORIGINAL])
        self.verify(sample(), 0)

    def test_empty_or_truncated(self):
        self.verify(b"")
        self.verify(b"<test-run>")

    def test_replaced_original_with_same_count(self):
        root = sample()
        root.find(f".//test-case[@classname='{checks.FIXTURE}']").set("fullname", "Other.OtherTest")
        self.verify(root)

    def test_missing_navigation_method(self):
        root = sample()
        root.find(f".//test-case[@classname='{checks.NAVIGATION}']").set("fullname", "Other.FakeNavigation")
        self.verify(root)

    def test_missing_vessel_method(self):
        root = sample()
        root.find(f".//test-case[@classname='{checks.VESSEL}']").set("fullname", "Other.FakeVessel")
        self.verify(root)

    def test_missing_voyage_method(self):
        root = sample()
        root.find(f".//test-case[@classname='{checks.VOYAGE}']").set("fullname", "Other.FakeVoyage")
        self.verify(root)

    def test_editor_floor_matches_unique_names(self):
        editor = checks.GAME / "Assets/Editor/D1Acceptance.cs"
        code = editor.read_text(encoding="utf-8-sig")
        names = [key + "." + name for key, names in checks.FIXTURES.items() for name in names]
        self.assertEqual(len(set(names)), len(names))
        self.assertGreaterEqual(len(names), 627)
        self.assertEqual(int(re.search(r"MinimumCases = (\d+);", code).group(1)), len(names))
        checks.verify_bindings(checks.GAME)

    @staticmethod
    def market_cases(root):
        return root.findall(f".//test-case[@classname='{checks.MARKET_SAVE}']")

    def test_provisions_and_weather_must_not_disappear(self):
        for method in ("Supply_ShortageAndRepaymentSurviveSaveAndReload",
                       "Coastal_ActualDriftStopsWhenAnchored",
                       "WeatherSave_OldWorldWithoutVoyageKeepsLegacy"):
            with self.subTest(method=method):
                root = sample()
                case = next(c for c in root.find("test-suite").findall("test-case") if c.get("methodname") == method)
                case.set("fullname", case.get("classname") + ".Unexpected")
                case.set("methodname", "Unexpected")
                self.verify(root)

    def test_reject_missing_payroll_watch_or_hiring_even_with_valid_counts(self):
        for name in ("Save.Tests.LegacyPayrollTests",
                     "Save.Tests.CrewPayTests",
                     "Save.Tests.CrewWatchTests",
                     "Save.Tests.HiringTests",
                     "Save.Tests.PassageTests",
                     "Save.Tests.PayrollTests",
                     "Save.Tests.WatchSaveTests"):
            with self.subTest(fixture=name):
                root = sample()
                case = next(c for c in root.find("test-suite").findall("test-case") if c.get("classname") == name)
                case.set("fullname", name + ".Replacement")
                case.set("methodname", "Replacement")
                self.verify(root)

    def test_diet_log_and_animal_clearance_required(self):
        for fixture in ("Survival.Tests.WatchHealthTests","Save.Tests.RationSummaryTests",
                        "Ecology.Tests.FaunaCrossingTests"):
            with self.subTest(fixture=fixture):
                root=sample()
                case=root.find(f".//test-case[@classname='{fixture}']")
                case.set("fullname",fixture+".Unrelated")
                case.set("methodname","Unrelated")
                self.verify(root)

    def test_encounter_and_battle_cases_required_even_if_totals_match(self):
        cases = (
            ("Save.Tests.SeaActionTests", "Encounter_FailedSettlementFreezesExactStep"),
            ("Combat.Tests.BattleStateTests", "SpecialShotRebindsCooldownAndDoesNotDirectlyChangeActors(2)"),
            ("Combat.Tests.BattleStateTests", "MooringPrecedesSimultaneousFireButNotOwnWreck(False,True,Escape)"),
        )
        for fixture, name in cases:
            with self.subTest(case=name):
                root = sample()
                entry = root.find(f".//test-case[@fullname='{fixture}.{name}']")
                self.assertIsNotNone(entry)
                method = name.split("(")[0]
                replacement = method + "(999)" if "(" in name else "Unrelated"
                entry.attrib.update(fullname=fixture + "." + replacement, name=replacement,
                                    methodname=replacement.split("(")[0])
                self.verify(root)

    def test_port_warrant_cases_and_fixture_identity(self):
        fixture = "Save.Tests.PortWarrantTests"
        for name, field, value in (
            ("Flags_RejectsMissingPolicyEvidence", "fullname", fixture + ".Replacement"),
            ("Flags_NoOldPriceBypassAfterFirstWarrant", "methodname", "LegacyReplacement"),
            ("Flags_StoredWarrantAndTaxRecomputeFromSupply", "classname", "Economy.Tests.PortWarrantTests"),
        ):
            with self.subTest(case=name):
                root = sample()
                case = root.find(f".//test-case[@fullname='{fixture}.{name}']")
                self.assertIsNotNone(case)
                case.set(field, value)
                self.verify(root)

    def test_patrol_case_cannot_be_replaced_at_same_total(self):
        fixture = "Save.Tests.PatrolTests"
        names = checks.FIXTURES[fixture]
        self.assertIn("Search_PhysicalFailureRollsBackBothShips", names)
        with tempfile.TemporaryDirectory() as tmp:
            path = Path(tmp) / "test.xml"
            for name in names:
                with self.subTest(case=name):
                    root = sample()
                    case = root.find(f".//test-case[@fullname='{fixture}.{name}']")
                    self.assertIsNotNone(case)
                    case.attrib.update(fullname=fixture + ".Replacement", name="Replacement",
                                       methodname="Replacement")
                    ET.ElementTree(root).write(path, encoding="utf-8")
                    with self.assertRaisesRegex(ValueError, "Missing tests"):
                        checks.verify_report(path)

    def test_systems_friend_is_the_editor_test_assembly(self):
        assets = checks.GAME / "Assets"
        tests = json.loads((assets / "Tests/EditMode/Save.Tests.asmdef").read_text(encoding="utf-8-sig"))
        systems = assets / "Scripts/Systems"
        rules = json.loads((systems / "Whalebone.Systems.asmdef").read_text(encoding="utf-8-sig"))
        self.assertEqual(tests["name"], "Save.Tests")
        self.assertEqual(rules["name"], "Whalebone.Systems")
        self.assertIn("Editor", tests["includePlatforms"])
        self.assertIn(rules["name"], tests["references"])
        self.assertNotIn(tests["name"], rules["references"])
        friends = (systems / "Save/AssemblyInfo.cs").read_text(encoding="utf-8-sig")
        self.assertRegex(friends, r'(?m)^\s*\[assembly:\s*InternalsVisibleTo\("Save\.Tests"\)\]')

    def test_encounter_guard_rejects_missing_legacy_reset(self):
        with tempfile.TemporaryDirectory() as tmp:
            tests = Path(tmp) / "Assets/Tests/EditMode"
            tests.mkdir(parents=True)
            for fixture, statements in checks.SAVE_GUARDS.items():
                (tests / (fixture + ".cs")).write_text("\n".join(statements), encoding="utf-8")
            checks.verify_bindings(Path(tmp))
            for fixture in ("SeaActionTests", "PortWarrantTests", "PatrolTests"):
                with self.subTest(fixture=fixture):
                    path = tests / (fixture + ".cs")
                    original = path.read_text(encoding="utf-8")
                    path.write_text(original.replace("SaveSystem.LegacyDbPath = null;", ""), encoding="utf-8")
                    with self.assertRaisesRegex(ValueError, fixture):
                        checks.verify_bindings(Path(tmp))
                    path.write_text(original, encoding="utf-8")

    def test_refit_rules_and_counter_required(self):
        for fixture in ("Save.Tests.RefitTransactionTests", "Navigation.Tests.LiveRefitTests", "Save.Tests.PumpHostTests",
                        "Combat.Tests.CombatObservationTests"):
            with self.subTest(fixture=fixture):
                root = sample()
                case = root.find(f".//test-case[@classname='{fixture}']")
                case.set("fullname", fixture + ".Unrelated")
                case.set("methodname", "Unrelated")
                self.verify(root)

    def test_bilge_and_hull_motion_required(self):
        for fixture in ("Save.Tests.HullDamageTests", "Navigation.Tests.FloodLoadTests"):
            with self.subTest(fixture=fixture):
                root = sample()
                case = root.find(f".//test-case[@classname='{fixture}']")
                case.set("fullname", fixture + ".Unrelated")
                case.set("methodname", "Unrelated")
                self.verify(root)

    def test_delivery_and_new_ship_required(self):
        for fixture in ("Save.Tests.DeliveryTests", "Navigation.Tests.SloopNavigationTests",
                        "Save.Tests.SloopFishingTests", "Ecology.Tests.SloopFaunaTests",
                        "Navigation.Tests.SloopHandlingTests"):
            with self.subTest(fixture=fixture):
                root = sample()
                case = root.find(f".//test-case[@classname='{fixture}']")
                case.set("fullname", fixture + ".Unrelated")
                case.set("methodname", "Unrelated")
                self.verify(root)

    def test_ecology_and_shipyard_trial_required(self):
        for fixture in ("Ecology.Tests.FaunaTests", "Navigation.Tests.SailComparisonTests"):
            with self.subTest(fixture=fixture):
                root=sample()
                case=root.find(f".//test-case[@classname='{fixture}']")
                case.set("fullname", fixture+".Unrelated")
                case.set("methodname", "Unrelated")
                self.verify(root)

    def test_hull_catalog_trials_and_estimates_required(self):
        for fixture in ("Economy.Tests.ShipyardEstimateTests", "Navigation.Tests.HullTrialTests",
                        "Navigation.Tests.ShipyardPlanTests"):
            with self.subTest(fixture=fixture):
                root=sample()
                case=root.find(f".//test-case[@classname='{fixture}']")
                case.set("fullname", fixture+".Unrelated")
                case.set("methodname", "Unrelated")
                self.verify(root)

    def test_missing_weather_ledger_row(self):
        root = sample()
        case = root.find(".//test-case[@classname='Save.Tests.MarketWeatherTests']")
        case.set("fullname","Save.Tests.MarketWeatherTests.Weather_Replacement")
        case.set("methodname","Weather_Replacement")
        self.verify(root)

    def test_counter_provisions_and_news_required(self):
        for fixture in ("Save.Tests.ProvisionCounterTests", "Save.Tests.PortNewsTests"):
            with self.subTest(fixture=fixture):
                root = sample()
                case = root.find(f".//test-case[@classname='{fixture}']")
                case.set("fullname", fixture + ".Unrelated")
                case.set("methodname", "Unrelated")
                self.verify(root)

    def test_skiff_recovery_and_assist_required(self):
        for fixture in ("Save.Tests.SkiffTests", "Save.Tests.SkiffSaveTests", "Save.Tests.SkiffAssistTests"):
            with self.subTest(fixture=fixture):
                root = sample()
                case = root.find(f".//test-case[@classname='{fixture}']")
                case.set("fullname", fixture + ".Replacement")
                case.set("methodname", "Replacement")
                self.verify(root)

    def test_incidents_and_rest_required(self):
        for fixture in ("Save.Tests.CampEventTests", "Save.Tests.CampRestTests", "Save.Tests.EventSaveTests", "Save.Tests.VoyageEventTests"):
            with self.subTest(fixture=fixture):
                root = sample()
                case = root.find(f".//test-case[@classname='{fixture}']")
                case.set("fullname", fixture + ".Replacement")
                case.set("methodname", "Replacement")
                self.verify(root)

    def test_missing_island_compatibility_case(self):
        root = sample()
        suite = root.find("test-suite")
        case = next(c for c in suite.findall("test-case") if c.get("methodname") ==
                    "Island_OldSeaOverlapStaysReadOnlyWithoutRelocation")
        suite.remove(case)
        for key in ("testcasecount", "total", "passed"):
            root.set(key, str(int(root.get(key)) - 1))
        self.verify(root)

    def test_missing_market_save_with_valid_counter(self):
        root = sample()
        root.find("test-suite").remove(self.market_cases(root)[0])
        for key in ("testcasecount", "total", "passed"):
            root.set(key, str(int(root.get(key)) - 1))
        self.verify(root)

    def test_duplicate_parameter_case(self):
        root = sample()
        first, second = self.market_cases(root)[:2]
        first.attrib.update(second.attrib)
        self.verify(root)

    def test_extra_duplicate_after_complete_run(self):
        root = sample()
        ET.SubElement(root.find("test-suite"), "test-case", dict(self.market_cases(root)[0].attrib))
        for key in ("testcasecount", "total", "passed"):
            root.set(key, str(int(root.get(key)) + 1))
        self.verify(root)

    def test_replaced_parameter_with_same_count(self):
        for fixture, method in ((checks.MARKET_SAVE, "MarketSave_DamagedJournalIsReadOnly"),
                                (checks.FIXTURE, "InvalidPayload_BlocksPreviewLoadAndReplacement")):
            with self.subTest(fixture=fixture):
                root = sample()
                replaced = method + '("other argument")'
                node = root.find(f".//test-case[@methodname='{method}']")
                node.set("name", replaced)
                node.set("fullname", fixture + "." + replaced)
                self.verify(root)

    def test_empty_or_inconsistent_market_instance(self):
        for key, value in (("fullname", ""), ("classname", "Other.Tests"), ("name", "Fake"),
                           ("methodname", "Fake")):
            with self.subTest(key=key):
                root = sample()
                self.market_cases(root)[0].set(key, value)
                self.verify(root)

    def test_missing_migration_or_port_case(self):
        for fixture in ("Save.Tests.MigrationTests", "Save.Tests.PortAccessTests"):
            with self.subTest(fixture=fixture):
                root = sample()
                node = root.find(f".//test-case[@classname='{fixture}']")
                node.attrib.update(fullname=f"{fixture}.Replacement", name="Replacement", methodname="Replacement")
                self.verify(root)

    def test_bad_counter_or_status(self):
        root = sample()
        root.set("failed", "1")
        self.verify(root)
        root = sample()
        root.find(".//test-case").set("result", "Skipped")
        self.verify(root)

    def test_wrong_platform(self):
        root = sample()
        root.find(".//property").set("value", "PlayMode")
        self.verify(root)

    def test_additional_fixture_must_also_pass(self):
        root = sample()
        for key in ("testcasecount", "total", "passed"):
            root.set(key, str(int(root.get(key)) + 1))
        extra = ET.SubElement(root.find("test-suite"), "test-case",
                              fullname="Other.NavigationTests.FairWind", result="Passed")
        self.verify(root, 0)
        extra.set("result", "Failed")
        self.verify(root)


if __name__ == "__main__":
    unittest.main(verbosity=2)
