"""Read-only, independent replay of the marked seed-68 Earn route. No Unity or .NET dependencies."""
import argparse
from contextlib import closing
import csv
from hashlib import sha256
import json
from pathlib import Path
import sqlite3

PORTS = ("santa_margarita", "cove_village")
# Base price, mass, slots, target stock in town and village.
GOODS = {"sugar": (16,18,1,42,10), "rum": (32,24,2,38,12), "tobacco": (38,9,1,30,18),
         "timber": (20,36,2,12,44), "dye": (28,12,1,18,31), "cocoa": (25,14,1,10,40),
         "hides": (22,18,1,13,37), "herbs": (18,6,1,10,43), "spice": (54,7,1,33,14),
         "silk": (80,5,1,28,5)}
# Counter limit, daily replacement, unit price, supply event number.
SUPPLY = {"ship_water": (40,12,1,101), "ship_food": (30,6,3,102)}


def check(test, message):
    if not test:
        raise ValueError(message)


def day(tick):
    return (tick+20000)//60000


def weather(tick):
    """Only price bands matter here. Coastal fog uses logarithmic interpolation of visibility."""
    def target(i):
        n = 68 ^ (i*2654435769 & 0xffffffff) ^ (i >> 32)
        n = ((n ^ (n >> 16))*2246822519) & 0xffffffff
        n = ((n ^ (n >> 13))*3266489917) & 0xffffffff
        n ^= n >> 16
        if n % 3 == 1:
            return 8, 1800, 1
        if n % 3 == 2:
            return 14, 4200, .25
        cloud = (n//3) % 8 if i else 0
        return 4, (135 if cloud == 6 else 7300 if cloud in (2, 3, 7) else 12000), 0

    segment, position = divmod(tick, 3000)
    a, b = target(segment), target(segment+1)
    u = max(0, position-2100) / 900
    blend = u*u*(3-2*u)
    wind, distance, rain = (x + blend*(y-x) for x, y in zip(a,b))
    if 135 in (a[1], b[1]):
        distance = a[1] * (b[1]/a[1])**blend
    band = 3 if wind >= 12 else 2 if distance <= 500 else 1 if rain >= .65 else 0
    return band, 10000 + 400*band


class Books:
    def __init__(self, flags):
        self.flags = flags
        self.scores, self.given = [0]*4, [-1]*4
        self.stores = {item: info[0] for item, info in SUPPLY.items()}
        self.stock = [{k: v[3+p] for k,v in GOODS.items()} for p in range(2)]
        self.cash, self.tax, self.cursor = [6000,1800], [0,0], 0
        self.observations, self.history, self.hold = [[],[]], [], {}
        self.money = 500

    def refresh(self, tick):
        days = day(tick) - self.cursor
        check(days >= 0, "Market day moved backwards")
        self.cursor += days
        for p, stock in enumerate(self.stock):
            for k, count in stock.items():
                stock[k] += max(-2*days, min(2*days, GOODS[k][3+p]-count))
        for k, (limit, refill, _, _) in SUPPLY.items():
            self.stores[k] = min(limit, self.stores[k]+refill*days)

    def quote(self, seq, tick, port, side, item, units, key):
        self.refresh(tick)
        p = PORTS.index(port)
        duty = (500,250)[p]
        premium, rebate, band, gains = 10000, 0, None, False
        if side == 3:
            limit, _, base, event = SUPPLY[item]
            n = self.stores[item]
            check(not p and 0 < units <= n, f"Counter limit at {seq}")
            gross = sum(base + int(n-i <= limit//4) for i in range(units))
            self.stores[item] -= units
            self.history.append([tick, key, event, units])
            source = "provision-v1"
        else:
            check(side in (0,1) and 1 <= units <= 4, f"Unexpected order at {seq}")
            band, bps = weather(tick)
            observed = [seq+self.cursor, tick, tick, 68, 1, band, bps]
            source = "trade-weather-v1"
            authority = (self.cursor//2 % 2)*2 + p
            other = authority ^ 1
            local = (tick + 20000) % 60000
            war = self.flags and self.cursor % 2 == 0 and local >= 30000
            military = war and item == ("timber","silk")[p]
            score = self.scores[authority]
            rebate = 150 if score >= 8 else 100 if score >= 4 else 0
            check(not (war and item == ("tobacco","dye")[p]), f"Embargo violated at {seq}")
            if rebate or military:
                source = "trade-warrant-v1"
                inspection = war and local % 10000 < 5000
                known = self.given[authority] == self.cursor
                observed += [authority+1, other+1, war, inspection, False, score, known, False, False, rebate, 0, 0]
                if military:
                    premium = 11000
                    gains = side == 1 and units >= 2 and not known
            self.observations[p].append(observed)
            # Whole receipt uses the standing before the first unit. Recognition affects later orders.
            gross = 0
            for _ in range(units):
                level = self.stock[p][item] + side
                demand = min(15500, max(6500, 10000+(24-level)*180))
                value = GOODS[item][0]*demand*(bps*premium//10000)*(9500 if side else 10500)
                gross += value//10**12 if side else (value+10**12-1)//10**12
                sign = 1 if side else -1
                self.stock[p][item] += sign
                self.hold[item] = self.hold.get(item,0) - sign
                check(0 <= self.stock[p][item] <= 96 and self.hold[item] >= 0, f"Commodity underflow at {seq}")
            check(sum(GOODS[k][2]*n for k,n in self.hold.items()) <= 40 and
                  sum(GOODS[k][1]*n for k,n in self.hold.items()) <= 1255, f"Fishing boat overloaded at {seq}")
            if gains:
                self.scores[authority] += 4
                self.scores[other] -= 1
                self.given[authority] = self.cursor
        tax = (gross*(duty-rebate)+9999)//10000
        change = gross if side == 1 else -gross
        self.money += change-tax
        self.cash[p] -= change
        self.tax[p] += tax
        check(min(self.money, *self.cash) >= 0, f"Insufficient funds at {seq}")
        return dict(source=source, band=band, premium=premium, rebate=rebate, base_tax=(gross*duty+9999)//10000,
                    award=gains, gross=gross, tax=tax, delta=change-tax, balance=self.money, scores=self.scores[:])


def due(age):
    return 3000 - 300*max(40, 75-age//20)//100


def replay(db, timeline, flags):
    check(db.execute("PRAGMA integrity_check").fetchall() == [("ok",)] and
          not db.execute("PRAGMA foreign_key_check").fetchall() and
          db.execute("PRAGMA user_version").fetchone() == (3,), "Invalid SQLite save")
    ((owner, money, registry, scores),) = db.execute("SELECT id,money,ship_id,reputation_json FROM players")
    ((ship, kind, hp, raw, crew, goods, stores),) = db.execute(
        "SELECT id,ship_type_id,hull,state_json,crew_json,cargo_json,supplies_json FROM ships")
    ((hand, notes),) = db.execute("SELECT id,memory_json FROM crew_agents")
    ((player, rev, cursor, count, town, village, version, opening),) = db.execute(
        "SELECT player_id,revision,market_day,receipt_count,town_json,village_json,rules_version,opening_json FROM market_state")
    trades = {r[1]: r for r in db.execute("SELECT * FROM trade_receipts ORDER BY revision")}
    postings = db.execute("SELECT player_id,sequence,kind,source_id,tick FROM asset_postings ORDER BY sequence").fetchall()
    start, state = json.loads(opening), json.loads(raw)
    ports = list(map(json.loads, (town,village)))
    trail, supply = state["passages"], state["survival"]
    marks, series, yard = trail["marks"], trail["series"], ports[0].pop("shipyardV1")
    check(owner == player == start["owner"] == trail["owner"] and registry == ship == start["ship"] == trail["ship"] and
          start["type"] == "small_fishing" and start["money"] == 500 and start["hull"] == 60 and
          start["cargo"] == {} and kind == "sloop" and hp == 150 and json.loads(crew) == [hand] and
          json.loads(goods) == {} and state["voyage"]["seed"] == 68 and state["weather_model"] == 1 and
          version == 1 and len(trades) == count and rev == 1 + len(postings) + cursor and
          len(marks) == len(timeline)*2-1 and len(set(r[3] for r in postings)) == len(postings),
          "Unexpected trial world, order count or roster")
    book = Books(flags)
    rows, cycles, memories = [], [], []
    last, cash, wages, provision = 0, 500, 0, [0,0]
    for i, (who, seq, source, key, tick) in enumerate(postings, 1):
        check(who == owner and seq == i and tick >= last, f"Posting order mismatch at {seq}")
        last = tick
        if source == "shipyard-v1":
            check(seq == len(postings) and key == yard["id"] and tick == yard["tick"], "Shipyard order mismatch")
            break
        if source != "payroll-v1":
            entry = trades.pop(key)
            client, _, revision, port, boat, side, item, units, gross, tax, delta, issued, paid = entry
            check(client == owner and ship == boat and seq+day(tick) == revision and issued == paid == tick,
                  f"Unlinked or delayed Earn receipt at {seq}")
            quote = book.quote(seq,tick,port,side,item,units,key)
            check((source,gross,tax,delta) == tuple(quote[k] for k in ("source","gross","tax","delta")),
                  f"Bad price, source or duty at {seq}: {entry} vs {quote}")
            rows.append(dict(cycle=len(cycles)+1, sequence=seq, tick=tick, port=port, side=side, item=item,
                             units=units, **quote))
            if side == 3:
                provision[item == "ship_food"] += units
            continue
        number = len(cycles)+1
        departure, end = marks[2*number-1:2*number+1]
        pay = end["payment"]
        member, = pay["members"]
        left, returned = departure["pose"]["tick"], departure["return"]["tick"]
        charge = (returned-left+59999)//60000
        check(0 < left < returned <= tick == end["pose"]["tick"] == pay["tick"] and
              pay["from"] == left and pay["to"] == returned and pay["passage"] == f"{series}_{number}" and
              pay["through"] == end["through"] == len(rows) and key == end["id"] == pay["id"] and
              end["crew"] == departure["crew"] == [hand] and member["id"] == hand and
              pay["days"] == pay["paid"] == pay["due"] == member["paid"] == member["due"] == charge and
              pay["choice"] == pay["bonus"] == member["bonus"] == 0 and not any(book.hold.values()) and
              pay["before"] == book.money and pay["profit"] == book.money-cash and
              pay["after"] == book.money-charge, f"Incorrect closed voyage {number}")
        memories.append(("payroll:"+key, member["event"]))
        wages += charge
        book.money -= charge
        cash = book.money
        water = 20 + provision[0] - 2*(tick//30000)
        food = 20 + provision[1] - 2*(tick//60000)
        line = dict(cycle=number, tick=tick, day=day(tick), money=cash, due=due(day(tick)), cargo=0,
                    village=book.cash[1], town=book.cash[0], water=water, food=food, orders=len(rows),
                    ready=cash >= due(day(tick)))
        check(all(timeline[number][k] == str(v) for k,v in line.items()) and
              line["ready"] == (number == len(timeline)-1), f"Wrong route checkpoint or readiness {number}")
        cycles.append(dict(line, wages=charge, profit=pay["profit"], scores=book.scores[:]))
    check(len(timeline) == len(cycles)+1 and not trades and source == "shipyard-v1" and
          state["voyage"]["tick"] == supply["tick"] == cycles[-1]["tick"] == last and
          supply["history"] == book.history and json.loads(stores) ==
          dict(water=cycles[-1]["water"], food=cycles[-1]["food"], fruit=0, fish=0, wood=0) and
          [(e["kind"],e["text"]) for e in json.loads(notes)["events"] if e["kind"].startswith("payroll:")] == memories,
          "Payment memory, provisions or final time mismatch")
    book.refresh(last)
    for p, port in enumerate(ports):
        check(port == dict(stock=book.stock[p], cash=book.cash[p], tax=book.tax[p], tariffBps=(500,250)[p],
                           eventBps=10000, weatherV1=book.observations[p]), f"Inventory, cash or observations at {PORTS[p]}")
    amount = due(cursor)
    n = len(cycles)+1
    check(cursor == day(last) and yard == {"id": key, "owner": owner, "ship": ship, "port": PORTS[0],
          "from": "small_fishing", "to": "sloop", "passage": f"{series}_{n}", "number": n,
          "through": count, "sequence": seq, "revision": rev-1, "tick": last, "age": cursor, "hull": 60,
          "before": cash, "charge": 3000, "allowance": 3000-amount, "due": amount, "after": money,
          "seal": yard["seal"]} and money == cash-amount and money >= 0 and
          sum(book.cash)+sum(book.tax)+money+wages+amount == 8300, "Trade-in, purse or total cash mismatch")
    reputation = {f"ensign_v1_{i}": x for i,x in enumerate(book.scores, 1)} if flags else {}
    check(json.loads(scores) == reputation, "Foreign office scores differ from trade replay")
    return dict(cycles=cycles, prices=rows, scores=book.scores, port_cash=book.cash, port_tax=book.tax,
                wages=wages, orders=len(rows), postings=len(postings), due=amount, before=cash, balance=money,
                warrants=sum(r["source"] == "trade-warrant-v1" for r in rows))


def audit(path, flags=True):
    path = Path(path).resolve(strict=True)
    if path.is_dir():
        path = path / "ordinary.db" if (path / ".review").is_file() else path / "route/ordinary.db"
    check(path.name == "ordinary.db" and (path.parent / ".review").is_file() and
          path.resolve(strict=True) == path and not path.is_relative_to(Path.home() / "AppData/LocalLow") and
          not any(Path(str(path)+ext).exists() for ext in ("-journal", "-wal", "-shm")),
          "Use a closed, marked Earn route")
    digest = sha256(path.read_bytes()).hexdigest()
    with (path.parent / "route.csv").open(encoding="utf-8-sig", newline="") as table:
        timeline = list(csv.DictReader(table))
    with closing(sqlite3.connect(path.as_uri()+"?mode=ro&immutable=1", uri=True)) as db:
        result = replay(db, timeline, flags)
    check(digest == sha256(path.read_bytes()).hexdigest(), "Fixture changed")
    result["sha256"] = digest
    return result


def compare(old, new):
    suffix = new["prices"]
    prefix = old["prices"][:len(suffix)]
    keys = ("cycle", "sequence", "tick", "port", "side", "item", "units", "band")
    check(len(prefix) == len(suffix) and all(all(a[k] == b[k] for k in keys)
          for a,b in zip(prefix,suffix)), "Trade schedules differ. Do not attribute a route change to duty.")
    n = len(new["cycles"])
    prior = old["cycles"][:n]
    check([(c["tick"], c["wages"]) for c in prior] == [(c["tick"], c["wages"]) for c in new["cycles"]],
          "Wages or return times differ")
    gross = sum((b["gross"]-a["gross"])*(1 if a["side"] == 1 else -1) for a,b in zip(prefix,suffix))
    duty = sum(a["tax"]-b["tax"] for a,b in zip(prefix,suffix))
    relief = sum(b["base_tax"]-b["tax"] for b in suffix)
    delta = new["before"]-prior[-1]["money"]
    check(delta == gross+duty, "Unexplained difference at purchase time")
    return dict(voyages=n, matched_receipts=len(prefix), old_balance=prior[-1]["money"], new_balance=new["before"],
                gross_gain=gross, tax_saved=duty, rebate=relief, extra_tax_before_rebate=relief-duty,
                net_gain=delta, gross_changed_at=[b["sequence"] for a,b in zip(prefix,suffix) if a["gross"] != b["gross"]],
                cycle_gains=[b["profit"]-a["profit"] for a,b in zip(prior,new["cycles"])])


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("current", type=Path, help="Marked current route, its parent or its ordinary.db")
    parser.add_argument("--legacy", type=Path, help="Optional pre-warrant Earn route to compare")
    parser.add_argument("--orders", action="store_true", help="Include recomputed individual orders in JSON")
    args = parser.parse_args()
    report = {"current": audit(args.current)}
    if args.legacy:
        report["legacy"] = audit(args.legacy, False)
        report["comparison"] = compare(report["legacy"], report["current"])
    if not args.orders:
        for label in ("current", "legacy"):
            if label in report:
                del report[label]["prices"]
    print(json.dumps(report, indent=2))
