"""Cold-start a delegated cutter encounter and verify clearance of one legal timber shipment."""
import argparse
import math
from pathlib import Path

from customs_results import DUTY, TOWN, inspect as customs
from delivery_results import completed_trace, run
from patrol_results import BERTH, HAILED, number, patrol, read, separate, source
from pennant_results import digest, exclusive_copy, require
from pennant_return import weather
from run_skiff import guarded


DELEGATE, CLEAR = STAGES = ("clearance-delegate", "clearance-pass")
CLEARED = 2


def orders(s, base):
    owner, ship = base.identity[:2]
    require(s.identity == base.identity and s.marks[:1] == base.marks and
            s.orders[:3] == base.orders and s.journal[:3] == base.journal and len(s.orders) == 6 and
            len(s.marks) == 2 and all("payment" not in m and "return" not in m for m in s.marks),
            "Unexpected world, payroll, earlier order or voyage")
    previous = base.tick
    observations = base.town["weatherV1"].copy()
    for seq, row, posting in zip((4,5,6), s.orders[3:], s.journal[3:]):
        issued, paid = row[-2:]
        require(max(previous,15000) <= issued <= paid < min(issued+750,20000) and
                weather(issued) == weather(paid) == (1,10400), "Order outside the rainy, low-patrol interval")
        covert = seq < 6
        source_kind = "trade-covert-v1" if covert else "trade-warrant-v1"
        # Stock 28 -> 29 -> 30 on each tobacco sale. Timber starts at 12 and receives the wartime premium.
        if covert:
            level = 29 if seq == 4 else 30
            gross = 38*(10000+(24-level)*180)*13520*9500//10**12
            terms = (1, "tobacco", 1, gross, 0, gross)
        else:
            gross = (20*12160*11440*10500+10**12-1)//10**12
            tax = (gross*500+9999)//10000
            terms = (0, "timber", 1, gross, tax, -gross-tax)
        require(row == (owner,row[1],seq,TOWN,ship,*terms,issued,paid) and
                posting == (owner,seq,source_kind,row[1],paid), f"Incorrect posting or sale price at {seq}")
        observations.append([seq,issued,paid,68,1,1,10400,1,2,True,False,False,2*(6-seq),True,
                             covert,False,100 if seq == 4 else 0,0,0])
        previous = paid
    port = dict(base.town, cash=6018, tax=12, stock=dict(base.town["stock"], tobacco=30, timber=11),
                weatherV1=observations)
    # The original timber sold in port. Only the last purchase remains at its full duty-inclusive cost.
    cost = -s.orders[-1][10]
    realized = sum(r[10] for r in s.orders[:-1])
    require(s.town == port and s.scores == dict(base.scores, ensign_v1_1=0) and
            s.cash == 500 + realized - cost == 470 and cost == 32 and sum(r[9] for r in s.orders) == 12 and
            s.goods == {"timber":1} and s.boat["cargo"] == 36 and s.marks[1]["pose"]["tick"] >= previous and
            s.marks[1]["pose"]["boat"]["cargo"] == 36, "Timber cost, duty, stock, launch or purse mismatch")
    return cost


def inspect(stage, s, base, previous, log):
    check_log(stage, log)
    cost = orders(s,base)
    require(s.role == ("helmsman" if stage == DELEGATE else "deckhand"), "Unexpected crew duty after handover")
    row = patrol(s,through=6)
    require(s.tick > previous.tick and s.stamp != previous.stamp and s.mode == "helm" and
            [r[0] for r in s.watch["members"]] == [base.identity[2]] and row[8:11] == ["",0,0],
            "Stale save, crew change or improper boarding receipt")
    if stage == DELEGATE:
        cutter = s.patrol["vessel"]
        require(s.tick < 25000 and s.boat["helm"] == 2 and not s.boat["anchored"] and
                not s.watch["captain"] and s.watch["helm"] == base.identity[2] and
                row[5:8] == [0,0,HAILED] and row[13:] == [0]*4 and cutter and not cutter["grounded"] and
                cutter["shipTypeId"] == "sloop" and cutter["helm"] == 1 and cutter["lastTick"] == s.tick and
                number(cutter["cargo"]) == 72, "Delegated helm or active patrol missing")
        other = number(cutter["x"]), number(cutter["z"])
        distance = math.dist(s.point,other)
        require(math.dist(s.point,BERTH) <= 97 and distance <= 76 and
                separate(s.point,other,s.boat["heading"],number(cutter["heading"])),
                "Cutter lost contact or overlapped the fishing vessel")
    else:
        first = previous.patrol["cases"][0]
        own = tuple(map(number,row[13:15]))
        other = tuple(map(number,row[15:17]))
        distance = math.dist(own,other)
        require(row[:5] == first[:5] and row[11:13] == first[11:13] and
                previous.tick < row[5] == row[6] <= s.tick and row[5] < 25000 and row[7] == CLEARED and
                s.patrol["vessel"] is None and s.boat["helm"] == 1 and s.boat["anchored"] and
                s.watch["captain"] and not s.watch["helm"] and math.dist(s.point,own) < .001 and
                math.dist(own,BERTH) <= 97 and 0 < distance <= 19, "Missing handover or legitimate clearance")
        require(s.marks == previous.marks and s.journal == previous.journal and s.orders == previous.orders and
                s.scores == previous.scores and s.town == previous.town and s.cash == previous.cash,
                "Reload or papers duplicated a payment or changed the outstanding wage account")
    print(stage, "tick", s.tick, "hail", row[4], "decision", row[5], "range m", round(distance,3),
          "helm", s.boat["helm"], "wallet", s.cash, "timber cost", cost, "duty", s.town["tax"],
          "postings", len(s.journal), flush=True)


MARKERS = {
    DELEGATE: ("clearance sold 1 balance 459", "clearance sold 2 balance 502",
               "settled timber 1 purse=470", "clearance patrol delegated"),
    CLEAR: ("clearance restored delegated", "clearance retaken", "clearance papers cleared"),
}


def check_log(stage, log):
    expected = ["[Voyage] PASS " + value for value in (*MARKERS[stage], stage+" complete")]
    expected.append("[Voyage] DONE "+stage)
    require(completed_trace(log, stage) and
            [line.strip() for line in log.splitlines() if line.strip() in expected] == expected,
            f"Missing, duplicate or misplaced live checks in {stage}")


def replay(root, fixture, check_only=False):
    root = guarded(root)
    lab = root / "TestPlayer/lab"
    src = source(fixture)
    require(lab.resolve(strict=True) == lab and not src.is_relative_to(root) and not root.is_relative_to(src.parents[2])
            and all((root / "game/Assets" / f).is_file() for f in ("ClearProbe.cs","DeliveryProbe.cs")),
            "Use separate marked customs and clearance builds")
    frozen = digest(src)
    customs(src, DUTY)
    base = previous = read(src)
    require(base.cash == 415 and base.goods == {"tobacco":2} and len(base.marks) == 1 and
            not base.patrol and base.tick < 15000, "Expected the original customs-duty checkpoint")
    db = lab / "save.db"
    if not check_only:
        require((root/"TestPlayer/WhalesIslandReef.exe").is_file() and
                all(f.name == "test.marker" for f in lab.iterdir()) and
                all(not (root/(stage+".log")).exists() for stage in STAGES), "Fresh player required")
        exclusive_copy(src,db)
    first = lab / (DELEGATE+".db")
    for stage in STAGES:
        target = lab / (stage+".db")
        if not check_only:
            run(root,stage,1280 if stage == DELEGATE else 1920)
            exclusive_copy(db,target)
        current = read(target)
        inspect(stage,current,base,previous,(root/(stage+".log")).read_text(encoding="utf-8",errors="replace"))
        previous = current
        if stage == DELEGATE:
            delegated = digest(first)
        require(digest(src) == frozen and digest(first) == delegated, "Original duty or delegated save changed")
    require(digest(db) == digest(target), "Live save differs from final checkpoint")
    print("Original duty and delegated checkpoints unchanged", frozen, delegated, flush=True)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("root", type=Path)
    parser.add_argument("--fixtures", type=Path, required=True, help="Marked customs player or its customs-duty.db")
    parser.add_argument("--check-only", action="store_true", help="Read both archived checkpoints without launching")
    args = parser.parse_args()
    replay(args.root, args.fixtures, args.check_only)
