"""A07-04.2 连续海面测试。岸上键鼠，水上逐步发合法船舶指令。只在本机外部工程中构建。"""
import argparse
from typing import NamedTuple
import csv
import json
import math
import os
from pathlib import Path
import shutil
import sqlite3
import subprocess
import tempfile

from run_player import prepare, HERE, GAME
from play_with_crew import child_environment


def instrument(project):
    probe = project / "Assets/VoyageProbe.cs"
    source = probe.read_text(encoding="utf-8-sig")
    marker = 'if (mode.StartsWith("crew-", StringComparison.Ordinal))'
    if source.count(marker) != 1 or source.count("sealed class VoyageProbe") != 1:
        raise ValueError("Review test driver before injecting")
    probe.write_text(source.replace("sealed class VoyageProbe", "sealed partial class VoyageProbe")
                     .replace("Time.realtimeSinceStartup > 85", "Time.realtimeSinceStartup > 400")
                     .replace(marker, 'if (mode.StartsWith("meals-", StringComparison.Ordinal)) '
                              'yield return Meals(); else ' + marker)
                     .replace(marker, 'if (mode.StartsWith("peace-", StringComparison.Ordinal)) '
                              'yield return PeaceStage(); else ' + marker)
                     .replace(marker, 'if (mode.StartsWith("victory-", StringComparison.Ordinal)) '
                              'yield return VictoryStage(); else ' + marker)
                     .replace(marker, 'if (mode.StartsWith("customs-", StringComparison.Ordinal)) '
                              'yield return CustomsStage(); else ' + marker)
                     .replace(marker, 'if (mode.StartsWith("cove-", StringComparison.Ordinal)) '
                              'yield return CoveDutyStage(); else ' + marker)
                     .replace(marker, 'if (mode.StartsWith("patrol-", StringComparison.Ordinal)) '
                              'yield return PatrolStage(); else ' + marker)
                     .replace(marker, 'if (mode.StartsWith("clearance-", StringComparison.Ordinal)) '
                              'yield return ClearanceStage(); else ' + marker)
                     .replace(marker, 'if (mode.StartsWith("pennant-", StringComparison.Ordinal)) '
                              'yield return PennantRoute(); else ' + marker)
                     .replace(marker, 'if (mode.StartsWith("refit-", StringComparison.Ordinal)) '
                              'yield return WorkshopStage(); else ' + marker)
                     .replace(marker, 'if (mode.StartsWith("damage-", StringComparison.Ordinal)) '
                              'yield return HullStage(); else ' + marker)
                     .replace(marker, 'if (mode.StartsWith("delivery-", StringComparison.Ordinal)) '
                              'yield return DeliveryStage(); else ' + marker)
                     .replace(marker, 'if (mode.StartsWith("yard-", StringComparison.Ordinal)) '
                              'yield return YardStage(); else ' + marker)
                     .replace(marker, 'if (mode.StartsWith("prices-", StringComparison.Ordinal)) '
                              'yield return WeatherCounter(); else ' + marker)
                     .replace(marker, 'if (mode.StartsWith("inn-", StringComparison.Ordinal)) '
                              'yield return InnStage(); else ' + marker)
                     .replace(marker, 'if (mode.StartsWith("counter-", StringComparison.Ordinal)) '
                              'yield return CounterStage(); else ' + marker)
                     .replace(marker, 'if (mode.StartsWith("skiff-", StringComparison.Ordinal)) '
                              'yield return TenderStage(); else ' + marker)
                     .replace(marker, 'if (mode.StartsWith("camp-", StringComparison.Ordinal)) '
                              'yield return CampStage(); else ' + marker)
                     .replace(marker, 'if (mode.StartsWith("book-", StringComparison.Ordinal)) '
                              'yield return BookStage(); else ' + marker)
                     .replace(marker, 'if (mode.StartsWith("provision-", StringComparison.Ordinal)) '
                              'yield return ProvisionsStage(); else ' + marker)
                     .replace(marker, 'if (mode.StartsWith("island-", StringComparison.Ordinal)) '
                              'yield return IslandStage(); else ' + marker), encoding="utf-8")
    for name in ["IslandProbe.cs", "IslandPilot.cs", "SloopPilot.cs", "StoresProbe.cs", "BookProbe.cs", "TenderProbe.cs","CounterProbe.cs","InnProbe.cs","WeatherMarketProbe.cs","YardProbe.cs","MarineProbe.cs","MealProbe.cs","DeliveryProbe.cs","HullProbe.cs","HullReadability.cs","WorkshopProbe.cs","PennantProbe.cs","PeaceProbe.cs","VictoryProbe.cs","PennantAfterProbe.cs","CustomsProbe.cs","CoveDutyProbe.cs","PatrolProbe.cs","ClearProbe.cs"]:
        shutil.copyfile(HERE / name, project / "Assets" / name)
    ship = project / "Assets/Scripts/Gameplay/HarborVoyage.cs"
    source = ship.read_text(encoding="utf-8-sig")
    marker = "var next = clock.Next;"
    if source.count(marker) != 1:
        raise ValueError("Review vessel interface before pilot test")
    source = source.replace("public long Tick => clock.Tick;",
                            "public long Tick => clock.Tick; internal WeatherFrame TestWeather => clock.Current;"
                            " internal SaveSystem.SavedSeaHost TestSea => action; internal FishingBoat TestVessel => boat;"
                            " internal SaveSystem.PatrolHost TestPatrol => patrol;"
                            " internal HarborSkiff TestSkiff => skiff; internal Whalebone.Systems.Save.HullReadings TestDamage => hullHost.Read();")
    ship.write_text(source.replace(marker, marker + "\n            VoyageProbe.IslandInput(boat, next);"), encoding="utf-8")


class RouteProfile(NamedTuple):
    """固定相同出发种子及货量的对照表。来源只决定用哪套期望，不从账面余额推算。"""
    source: str
    sugar_sale: tuple
    herbs_buy: tuple
    herbs_sale: tuple

    def trades(self, loss=False):
        # 港口、方向、货物、数量、毛额、税、净额、天气档、基点。
        load = ("santa_margarita", 0, "sugar", 10, 132, 7, -139, 0, 10000)
        sell = ("santa_margarita", 1, "sugar", 10, 110, 6, 104, 0, 10000)
        return ([load, sell] * 2 if loss else []) + [
            load, ("cove_village", 1, "sugar", 10, *self.sugar_sale, 3, 11200),
            ("cove_village", 0, "herbs", 6, *self.herbs_buy, 3, 11200),
            ("santa_margarita", 1, "herbs", 6, *self.herbs_sale, 1, 10400),
        ]

    def cash(self, orders=4, loss=False):
        return 500 + sum(row[6] for row in self.trades(loss)[:orders])

    @property
    def profit(self):
        return self.cash() - 500

    @property
    def share_after(self):
        return self.cash() - 3 - (self.profit - 3) // 5


LEGACY = RouteProfile("trade-v1", (170, 5, 165), (83, 3, -86), (119, 6, 113))
WEATHER = RouteProfile("trade-weather-v1", (192, 5, 187), (92, 3, -95), (123, 7, 116))


def read_profile(con, orders=4, loss=False, required=None):
    """核对全部交易货物，允许后续补给和薪酬使用各自独立的凭证。"""
    rows = con.execute("""
        SELECT r.port_id,r.side,r.item_id,r.units,r.gross,r.tax,r.delta,
               r.revision,r.issued,r.tick,p.kind,p.tick
          FROM trade_receipts r LEFT JOIN asset_postings p
            ON p.player_id=r.player_id AND p.source_id=r.order_id
           AND p.kind IN ('trade-v1','trade-weather-v1')
         WHERE r.side IN (0,1) ORDER BY r.revision""").fetchall()
    if len(rows) != orders or orders not in ((5, 7, 8) if loss else (1, 3, 4)):
        raise ValueError("Wrong number of island trades")
    rates = {LEGACY.source: LEGACY, WEATHER.source: WEATHER}.get(rows[0][10])
    if rates is None or required is not None and required != rates.source:
        raise ValueError("Unexpected island price rules")
    town, village = map(json.loads, con.execute("SELECT town_json,village_json FROM market_state").fetchone())
    proof = {"santa_margarita": [], "cove_village": []}
    for row, expected in zip(rows, rates.trades(loss)):
        revision, issued, tick, kind, posted = row[7:]
        if (row[:7] != expected[:7] or kind != rates.source or posted != tick or
                not 0 <= tick-issued < 750):
            raise ValueError("Price, tax, source or validity mismatch at revision " + str(revision))
        if rates == WEATHER:
            proof[row[0]].append([revision, issued, tick, 68, 1, *expected[7:]])
    for port, key in ((town, "santa_margarita"), (village, "cove_village")):
        if port.get("weatherV1") != (proof[key] or None):
            raise ValueError("Weather evidence does not match fixed route for " + key)
    return rates


def route_profile(path, orders=4, loss=False):
    con = sqlite3.connect(path.resolve(strict=True).as_uri()+"?mode=ro", uri=True)
    try:
        return read_profile(con, orders, loss)
    finally:
        con.close()


STAGES = {
    "island-out": ("reef_islet", {"sugar": 10}, 180, 1),
    "island-cove": ("cove_village", {"herbs": 6}, 36, 3),
    "island-return": ("santa_margarita", {}, 0, 4),
    "island-check": ("santa_margarita", {}, 0, 4),
}


def inspect(lab, stage, loss=False, required=None):
    site, cargo, mass, orders = STAGES[stage]
    if loss:
        orders += 4
    con = sqlite3.connect((lab/"save.db").as_uri() + "?mode=ro", uri=True)
    try:
        if (con.execute("PRAGMA integrity_check").fetchall() != [("ok",)]
                or con.execute("PRAGMA foreign_key_check").fetchall()):
            raise ValueError("Inconsistent game save")
        rates = read_profile(con, orders, loss, required)
        purse = rates.cash(orders, loss)
        captains = con.execute("SELECT name,money,location_json FROM players").fetchall()
        ships = con.execute("SELECT cargo_json,state_json FROM ships").fetchall()
        if len(captains) != 1 or len(ships) != 1 or con.execute("SELECT count(*) FROM crew_agents").fetchone()[0] != 1:
            raise ValueError("Duplicate entity")
        captain = captains[0]
        position = json.loads(captain[2])
        state = json.loads(ships[0][1])
        voyage = state["voyage"]
        marks = state["passages"]["marks"]
        duty = state["watch"]
        if (captain[:2] != ("群岛", purse) or json.loads(ships[0][0]) != cargo or voyage["boat"]["cargo"] != mass
                or voyage["tick"] != voyage["boat"]["lastTick"] or duty["tick"] != voyage["tick"]
                or len(marks) != 2 or marks[0]["through"] != 0 or marks[1]["through"] != (5 if loss else 1)
                or marks[1]["pose"]["tick"] <= marks[0]["pose"]["tick"]):
            raise ValueError("Purse, cargo, weight or voyage clock mismatch")
        if stage == "island-check":
            # A second departure before payment explicitly reopens the original shift.
            with sqlite3.connect((lab/"island-return.db").as_uri()+"?mode=ro", uri=True) as other:
                previous = json.loads(other.execute("SELECT state_json FROM ships").fetchone()[0])
            prior = previous["passages"]["marks"][1]
            if (position["type"] != "open_sea" or voyage["mode"] != "helm" or voyage["boat"]["anchored"]
                    or not duty["captain"] or "return" in marks[1] or "payment" in marks[1]
                    or marks[1] != {k:v for k,v in prior.items() if k!="return"}
                    or state["passages"]["series"] != previous["passages"]["series"]
                    or voyage["tick"] <= prior["return"]["tick"]):
                raise ValueError("Unpaid departure lost or reset its original shift")
        elif (position["portId"] != site or voyage["mode"] != "shore" or not voyage["boat"]["anchored"]
                or (site != "santa_margarita" and (voyage["shoreId"] != site or voyage["berthId"] != site))
                or ("return" in marks[1]) != (stage=="island-return")):
            raise ValueError("Wrong port, berth or return record")
        a, b = map(json.loads, con.execute("SELECT town_json,village_json FROM market_state").fetchone())
        expected = rates.trades(loss)[:orders]
        if (purse + sum(p["cash"]+p["tax"] for p in (a,b)) != 8300
                or a["tax"] + b["tax"] != sum(r[5] for r in expected)
                or con.execute("SELECT count(*) FROM asset_postings").fetchone()[0] != orders):
            raise ValueError("Settlement mismatch")
        stats = dict(site=position["portId"] or position["type"], tick=voyage["tick"], purse=purse, mass=mass, orders=orders,
                     town=a["cash"], village=b["cash"], tax=a["tax"] + b["tax"], pricing=rates.source)
    finally:
        con.close()
    if stage != "island-check":
        with (lab/(stage+"-route.csv")).open(encoding="utf-8-sig") as stream:
            rows = list(csv.DictReader(stream))
        if len(rows) < 10 or int(rows[-1]["waypoint"]) != 7:
            raise ValueError("Missing route")
        distance = 0
        for u,v in zip(rows,rows[1:]):
            dt = int(v["tick"])-int(u["tick"])
            d = math.hypot(float(v["x"])-float(u["x"]),float(v["z"])-float(u["z"]))
            if not 0 < dt <= 50 or not (d <= dt/50*12 + .001):
                raise ValueError("Time gap or discontinuous route")
            distance += d
        stats.update(metres=round(distance,3), samples=len(rows))
    return stats


def inspect_supplies(lab, stage):
    con = sqlite3.connect((lab / "save.db").as_uri() + "?mode=ro", uri=True)
    try:
        if con.execute("PRAGMA integrity_check").fetchall() != [("ok",)] or con.execute("PRAGMA foreign_key_check").fetchall():
            raise ValueError("Supply integrity or foreign key error")
        stores, serialized = con.execute("SELECT supplies_json,state_json FROM ships").fetchone()
        state = json.loads(serialized)
        origin = state["survival"]
        if state["weather_model"] != 1 or origin["seed"] != 68 or origin["people"] != 2 or origin["origin"] != 0:
            raise ValueError("Unknown starting state")
        if origin["tick"] != state["voyage"]["tick"] or origin["water"] != 20 or origin["food"] != 20:
            raise ValueError("Clock or opening mismatch")
        if stage.startswith("island-"):
            incidents = state["events"]["log"]
            if sum(r[0] == 7 and r[1] == 11250 for r in incidents) != 1:
                raise ValueError("Expected a single lookout sighting")
            if len({(r[0],r[1]//2500) for r in incidents}) != len(incidents):
                raise ValueError("Duplicate incident")
        entries = origin["history"]
        if stage.startswith("provision-"):
            expected = (0,0,0,0,0)
            planned = []
            if not 660000 <= origin["tick"] < 670000:
                raise ValueError("Unexpected shortage checkpoint")
        else:
            planned = [(4,1),(3,2),(8,1),(1,8),(2,3),(3,3),(5,1),(6,2),(9,1)]
            if stage == "island-out":
                expected = (26,22,3,0,1)
            else:
                planned += [(7,1),(5,1),(3,3),(3,3),(3,1)]
                expected = (24,22,1,0,7) if stage == "island-cove" else (20,21,0,0,7)
        if (len(set(e[1] for e in entries)) != len(entries)
                or [(e[2],e[3]) for e in entries] != planned
                or list(e[0] for e in entries) != sorted(e[0] for e in entries)):
            raise ValueError("Missing, duplicate or out-of-order supply actions")
        actual = json.loads(stores)
        if actual != dict(zip(("water","food","fruit","fish","wood"),expected)):
            raise ValueError("Wrong supply totals")
        return dict(actual, actions=len(entries), saved_tick=origin["tick"])
    finally:
        con.close()


def run(root, stage, supplies=False, loss=False, animals=False):
    root = root.resolve(strict=True)
    folder = root / "TestPlayer"
    lab = folder / "lab"
    if (not (root / ".voyage-lab").is_file() or not (lab / "test.marker").is_file()
            or not (root / "game/Assets/IslandProbe.cs").is_file() or (lab / "legacy.db").exists()
            or root.is_relative_to(GAME.parent) or root.is_relative_to(Path.home() / "AppData/LocalLow")
            or (lab / "save.db").resolve().parent != lab):
        raise ValueError("Only isolated island builds")
    watch = stage in ("provision-watch", "provision-reload")
    loss_resume = stage=="book-loss" and loss
    if (stage not in STAGES and not watch and not loss_resume) or (lab / "save.db").exists() == (stage in ("island-out","provision-watch")):
        raise ValueError("Unexpected route stage")
    # 新航线必须实际写出天气来源。旧档仅在返港复看或工资后再出航时沿用旧口径。
    rates = (route_profile(lab/"save.db", 8 if loss else 4, loss)
             if stage == "island-check" or loss_resume else WEATHER)
    log = root / (stage + ".log")
    width = 1280 if stage in ("island-out","island-return") else 1920
    result = subprocess.run([folder/"WhalesIslandReef.exe", "-batchmode", "-force-d3d11",
                             "-screen-fullscreen", "0", "-screen-width", str(width),
                             "-screen-height", str(width*9//16), "-logFile", log],
                            env=dict(child_environment(), WIR_STAGE=stage, WIR_SEA_CHECK="1" if animals else "0", WIR_STORES="1" if supplies else "0",
                                     WIR_LOSS="1" if loss else "0", WIR_ISLAND_TERMS=rates.source), cwd=folder, timeout=430,
                            creationflags=subprocess.CREATE_NO_WINDOW)
    trace = log.read_text(encoding="utf-8", errors="replace")
    if result.returncode or "[Voyage] DONE " + stage not in trace or "[Voyage] FAIL" in trace:
        raise RuntimeError(f"{stage} returned {result.returncode}. Inspect {log}")
    if loss and (stage=="island-check" or loss_resume):
        stats=inspect_loss(lab,loss_resume,rates.source)
    else:
        stats = {} if watch else inspect(lab, stage, loss, rates.source)
    if supplies or watch:
        stats.update(inspect_supplies(lab, stage))
    shutil.copyfile(lab/"save.db",lab/(stage+".db"))
    print(stage, trace.count("[Voyage] PASS"), stats, flush=True)


def inspect_loss(lab, resumed, required=None):
    con = sqlite3.connect((lab/"save.db").as_uri()+"?mode=ro",uri=True)
    try:
        if con.execute("PRAGMA integrity_check").fetchall()!=[("ok",)] or con.execute("PRAGMA foreign_key_check").fetchall():
            raise ValueError("Loss save damaged")
        ((money,),)=con.execute("SELECT money FROM players")
        ((serialized,),)=con.execute("SELECT state_json FROM ships")
        state=json.loads(serialized)
        marks=state["passages"]["marks"]
        payment=marks[2]["payment"]
        rates=read_profile(con, 8, loss=True, required=required)
        before=rates.cash(8, loss=True)
        after=before-3
        profit=before-500
        postings=con.execute("SELECT kind,source_id FROM asset_postings ORDER BY sequence").fetchall()
        ((x,y),)=con.execute("SELECT town_json,village_json FROM market_state")
        tax_bank=sum(port["tax"]+port["cash"] for port in map(json.loads,[x,y]))
        if (profit>=0 or len(postings)!=9 or payment["days"]!=3 or payment["due"]!=3
                or postings[-1]!=("payroll-v1",payment["id"]) or money!=after or tax_bank+money+3!=8300
                or payment["before"]!=before or payment["after"]!=after or payment["profit"]!=profit
                or payment["bonus"]!=0 or payment["paid"]!=3 or payment["choice"]!=0
                or len(marks)!=(4 if resumed else 3) or state["voyage"]["mode"]!=("helm" if resumed else "shore")
                or resumed and (marks[3]["through"]!=8 or marks[3]["pose"]["tick"]<=payment["tick"]
                    or marks[3]["pose"]["tick"]>state["voyage"]["tick"] or "payment" in marks[3])):
            raise ValueError("Loss settlement or reopened sailing mismatch")
        return dict(trade=profit, wages=3, bonus=0, silver=after, departure=resumed, tick=state["voyage"]["tick"], pricing=rates.source)
    finally:
        con.close()


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--output", type=Path)
    parser.add_argument("--counter", action="store_true", help="港口消息、船用食水和薪酬联动")
    parser.add_argument("--animals", action="store_true", help="三岛航程附加海洋观察和实际视野检查")
    parser.add_argument("--meals", action="store_true", help="新档与三岛旧餐次重载，须提供 --fixtures")
    parser.add_argument("--peace",action="store_true",help="撤离、放行、降旗后等待，使用 --encounter 的输出")
    parser.add_argument("--victory",action="store_true",help="双人接舷，使用 --after return 的输出")
    parser.add_argument("--customs",action="store_true",help="四旗港令、战时供货、查扣和放行")
    parser.add_argument("--cove-duty",action="store_true",help="渔村旗号、物资、扣查与解除，需要三岛 --fixtures")
    parser.add_argument("--patrol",action="store_true",help="海上巡查、缴款或留置，需传入 --customs 输出")
    parser.add_argument("--clearance",action="store_true",help="船员委托、收回船舵与合法货单，需要 --customs 输出")
    parser.add_argument("--after",choices=("boarding","return"),help="从已有 --encounter 测试输出复跑接舷战败或收降返航")
    parser.add_argument("--encounter",action="store_true",help="双船交锋、装填续档和两种结局，需传入 --delivery 的 --fixtures")
    parser.add_argument("--refit",action="store_true",help="舱底泵、货架与加强帆布，--fixtures 可传入 --delivery 的隔离输出")
    parser.add_argument("--damage",action="store_true",help="撞击、抢修、沉没、拖救和分批打捞")
    parser.add_argument("--delivery", action="store_true", help="交船确认、换船、登船和海上重开")
    parser.add_argument("--yard", action="store_true", help="船坞样船检视、试航、估价和重开")
    parser.add_argument("--prices", action="store_true", help="天气换档、同价失效和交易重开")
    parser.add_argument("--inn", action="store_true", help="酒馆步行、柜台招募、夜间与冷读")
    parser.add_argument("--skiff", action="store_true", help="新建空档验证放艇、上岸、回收故障和离岸渡送")
    parser.add_argument("--fixtures", type=Path, help="三岛测试输出目录。与 --delivery 一同使用时，提供独立跑商测试导出的 before.db 所在目录")
    parser.add_argument("--watch", action="store_true", help="五天气、十一日消耗与英文界面独立验证")
    parser.add_argument("--loss", action="store_true", help="同港买卖亏损后出海、三岛返港、工资和二次出航")
    parser.add_argument("--logbook", action="store_true", help="返港支付四方案、重开、签约、轮值与再离港")
    parser.add_argument("--supplies", action="store_true", help="加测捕捞、采集、营火、重开和食水结算")
    parser.add_argument("--backend", choices=("mono", "il2cpp"), default="mono")
    args = parser.parse_args()
    if sum([bool(args.after),args.clearance,args.patrol,args.cove_duty,args.customs,args.victory,args.peace,args.encounter,args.refit,args.damage,args.delivery,args.meals,args.yard,args.prices,args.inn,args.skiff,args.counter])>1 or (args.after or args.clearance or args.patrol or args.cove_duty or args.customs or args.victory or args.peace or args.encounter or args.refit or args.damage or args.delivery or args.meals or args.skiff or args.counter or args.inn or args.prices or args.yard) and (
            args.loss or args.logbook or args.watch or args.supplies):
        parser.error("Run exclusive port and skiff replays on separate fresh builds")
    if args.animals and (args.after or args.clearance or args.patrol or args.cove_duty or args.customs or args.victory or args.peace or args.encounter or args.refit or args.damage or args.delivery or args.meals or args.counter or args.yard or args.inn or args.skiff or args.prices or args.watch or args.loss):
        parser.error("Choose a three-island route for wildlife")
    if args.meals and not args.fixtures:
        parser.error("--meals requires a completed weather --logbook build")
    if args.peace and not args.fixtures:
        parser.error("Use --peace with --fixtures")
    if args.victory and not args.fixtures:
        parser.error("Use --victory with --fixtures")
    if args.cove_duty and not args.fixtures:
        parser.error("Use --cove-duty with --fixtures from a completed three island replay")
    if args.patrol and not args.fixtures:
        parser.error("Use --patrol with --fixtures from a completed customs replay")
    if args.clearance and not args.fixtures:
        parser.error("Use --clearance with --fixtures from a completed customs replay")
    if args.after and not args.fixtures:
        parser.error("Use --after with --fixtures from a completed --encounter replay")
    if args.encounter and not args.fixtures:
        parser.error("Use --encounter with --fixtures")
    if args.fixtures and not (args.after or args.clearance or args.patrol or args.cove_duty or args.victory or args.peace or args.encounter or args.skiff or args.counter or args.meals or args.delivery or args.damage or args.refit):
        parser.error("Use --fixtures with --clearance, --patrol, --cove-duty, --victory, --peace, --after, --encounter, --skiff, --counter, --meals, --refit, --damage or --delivery")
    if args.loss and (args.logbook or args.watch or args.supplies):
        parser.error("Run the loss branch separately on fresh state")
    if args.logbook and args.watch:
        parser.error("The logbook requires the full island route")
    root = args.output.resolve() if args.output else Path(tempfile.mkdtemp(prefix="wir-islands-")).resolve()
    if root.is_relative_to(GAME.parent) or root.is_relative_to(Path.home()/"AppData/LocalLow"):
        raise ValueError("Use an independent build outside game and saves")
    if args.output:
        root.mkdir(parents=True)
    print(root, flush=True)
    project = root/"game"
    prepare(project, False)
    instrument(project)
    (root/".voyage-lab").touch(exist_ok=False)
    version = (project/"ProjectSettings/ProjectVersion.txt").read_text().splitlines()[0].split()[-1]
    editor = Path(os.environ["ProgramFiles"])/f"Unity {version}/Editor/Unity.exe"
    subprocess.run([editor, "-batchmode", "-quit", "-force-d3d11", "-projectPath", project,
                    "-executeMethod", "VoyageBuild.Run", "-logFile", root/"build.log"], cwd=root,
                   env=dict(child_environment(), WIR_BACKEND=args.backend, WIR_PREVIEW="0"),
                   timeout=1800, check=True, creationflags=subprocess.CREATE_NO_WINDOW)
    lab = root/"TestPlayer/lab"
    lab.mkdir()
    (lab/"test.marker").touch(exist_ok=False)
    if args.meals:
        from meal_results import replay
        replay(root,args.fixtures)
        return
    if args.peace:
        from pennant_peace import replay
        replay(root,args.fixtures)
        return
    if args.victory:
        from pennant_victory import replay
        replay(root,args.fixtures)
        return
    if args.customs:
        from customs_results import replay
        replay(root)
        return
    if args.cove_duty:
        from cove_duty import replay
        replay(root,args.fixtures)
        return
    if args.patrol:
        from patrol_results import replay
        replay(root,args.fixtures)
        return
    if args.clearance:
        from clearance_results import replay
        replay(root,args.fixtures)
        return
    if args.after:
        if args.after == "return":
            from pennant_return import replay
        else:
            from pennant_loss import replay
        replay(root,args.fixtures)
        return
    if args.encounter:
        from pennant_results import replay
        replay(root,args.fixtures)
        return
    if args.refit:
        from refit_results import replay
        replay(root,args.fixtures)
        return
    if args.damage:
        from damage_results import replay, large
        replay(root)
        if args.fixtures:
            large(root,args.fixtures)
        return
    if args.delivery:
        from delivery_results import replay, voyage, earned
        replay(root)
        voyage(root)
        if args.fixtures:
            earned(root, args.fixtures/"before.db")
        return
    if args.yard:
        from yard_results import replay
        replay(root)
        return
    if args.prices:
        from weather_market import replay
        replay(root)
        return
    if args.inn:
        from inn_results import replay
        replay(root)
        return
    if args.counter:
        from counter_results import replay
        replay(root,args.fixtures)
        return
    if args.skiff:
        from run_skiff import replay
        replay(root, args.fixtures)
        return
    for stage in (("provision-watch", "provision-reload") if args.watch else STAGES):
        run(root, stage, args.supplies or args.logbook, args.loss, args.animals)
    if args.loss:
        run(root, "book-loss", loss=True)
    if args.logbook:
        from book_results import exercise, camp
        camp(root)
        exercise(root)


if __name__ == "__main__":
    main()
