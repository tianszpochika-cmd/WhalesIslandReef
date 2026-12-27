"""Check A07-14 links and game examples. No game process or external services."""
import csv
import hashlib
import re
import sys
from math import ceil, floor
from pathlib import Path


def review(repo, path, report):
    raw = path.read_bytes()
    doc = raw.decode("utf-8-sig")
    assert "\uFFFD" not in doc
    links = re.findall(r"\]\(([^()]+)\)", doc)
    assert links
    for link in links:
        target = (repo / "docs/game/design" / link.split("#", 1)[0]).resolve()
        assert target.is_relative_to(repo) and target.is_file(), link
    tables = re.findall(r"(?:^\|.*$\n?)+", doc, flags=re.MULTILINE)
    assert tables
    for table in tables:
        assert len({row.count("|") for row in table.splitlines()}) == 1, table
    for item in ("A07-14", "Q07", "EffectiveSkill", "LoadedCount", "A07-15", "A07-17",
                 "fire_cannon", "board", "30.001°", "150 变 138", "6 比 4", "命中",
                 "退避", "投降", "收降", "接舷", "战利品", "版本化", "双语"):
        assert item in doc, item

    designs = (repo / "game/Assets/Scripts/Systems/Navigation/HullDesign.cs").read_text("utf-8")
    rows = [s.split(",") for s in re.findall(r'new HullDesign\("([^)]*)\)', designs)]
    assert [int(row[6]) for row in rows] == [0, 8, 12, 16, 24]
    assert [int(row[7]) for row in rows[:2]] == [60, 150]
    # Fixed, independently worked examples. The general game rule lives only in Systems/Combat.
    checks = [
        ("reference", 7 + 4 - 3, 8),
        ("edge", 7 + 4 - 3 - ceil(30 / 10), 5),
        ("outside", "rejected" if 30.001 > 30 else "inside", "rejected"),
        ("miss", 7 + 4 - ceil(180 / 30) - 1, 4),
        ("range", "rejected" if 180.001 > 180 else "inside", "rejected"),
        ("fatigue", 8 - floor(75 / 25), 5),
        ("half_skill", 7 + floor(2 * 1.5) - 3, 7),
        ("rain_and_roll", 8 - 3 - 1, 4),
        ("damage", int(rows[1][7]) - 12, 138),
        ("readiness", 300 - 150, 150),
        ("boarding", 2 + floor(2 * 1) + 2, 6),
        ("injury", max(1, 100 - 6), 94),
        ("share", min(3, ceil(10 / 4)), 3),
        ("capacity", min(1, ceil(10 / 4)), 1),
    ]
    for label, actual, expected in checks:
        assert actual == expected, (label, actual, expected)
    for goods in range(121):
        for capacity in range(121):
            moved = min(capacity, ceil(goods / 4))
            assert 0 <= moved <= min(capacity, goods) and goods - moved + moved == goods
    if report:
        with Path(report).open("w", encoding="utf-8", newline="") as stream:
            writer = csv.writer(stream)
            writer.writerow(("Example", "Actual", "Expected"))
            writer.writerows(checks)
    print("links", len(links), "tables", len(tables), "examples", len(checks),
          "single-item combinations", 121 * 121, "SHA256", hashlib.sha256(raw).hexdigest())


if __name__ == "__main__":
    if not 2 <= len(sys.argv) <= 4:
        raise SystemExit("python -B review_design.py REPO [DRAFT] [CSV]")
    if not __debug__:
        raise SystemExit("Run without -O when checking assertions")
    base = Path(sys.argv[1]).resolve(strict=True)
    draft = Path(sys.argv[2]) if len(sys.argv) > 2 else base / "docs/game/design/COMBAT.md"
    review(base, draft, sys.argv[3] if len(sys.argv) > 3 else None)
