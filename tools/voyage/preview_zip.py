"""A09-08。只封装已有的独立离线 Mono 试玩构建。离线包不复制开发机模型、服务、凭据或调试符号。"""
import argparse
from hashlib import sha256
from pathlib import Path
import zipfile


def package(root, name):
    root = Path(root).resolve(strict=True)
    preview = root / "Preview"
    target = root / name
    if Path(name).name != name or not name.endswith(".zip") or target.exists():
        raise ValueError("Use a fresh .zip name")
    managed = preview / "WhalesIslandReef_Data/Managed"
    if (not (root / ".voyage-lab").is_file() or (root / "game/Assets/VoyageProbe.cs").exists()
            or not (preview / "WhalesIslandReef.exe").is_file() or not (preview / "试玩说明.txt").is_file()
            or (managed.parent / "app.info").read_text(encoding="utf-8-sig").splitlines() !=
            ["Whalebone Studio Preview", "WhalesIslandReef"]):
        raise ValueError("Expected a Preview player")
    for module in ["Assembly-CSharp.dll", "Whalebone.Agent.Runtime.dll", "Whalebone.Systems.dll"]:
        data = (managed / module).read_bytes()
        if any(tag in data for tag in [b"VoyageProbe", b"LongSailingProbe", b"MenuProbe", b"AudioProbe", b"MarketProbe", b"IslandProbe", b"IslandPilot", b"SloopPilot", b"SloopLeg", b"TurnUnderOars", b"MealProbe", b"MealLayout", b"ObserveWater", b"MarineProbe", b"WorkshopProbe", b"WorkshopStage", b"PumpPurchase", b"RackPurchase", b"RefitPay", b"HullProbe", b"HullReadability", b"HullStage", b"TestDamage", b"StrikePier", b"LargeHull", b"DeliveryProbe", b"DeliveryStage", b"BoardSloop", b"LeaveSloop", b"InspectDelivery", b"YardProbe", b"YardStage", b"WeatherMarketProbe", b"WeatherCounter", b"RealtimeProbe", b"BeginTrace", b"InnProbe", b"InnStage", b"CounterProbe", b"CounterStage", b"TenderStage", b"TenderProbe", b"TestSkiff", b"BookProbe", b"BookStage", b"StoresProbe", b"ProvisionsStage", b"ProfileDeck"]):
            raise ValueError("Unexpected test component")
    sources = {}
    for file in sorted(preview.rglob("*")):
        path = file.relative_to(preview)
        if not file.is_file() or any(p.endswith("_DoNotShip") for p in path.parts):
            continue
        if (not file.resolve().is_relative_to(preview) or file.suffix.lower() in
                {".pdb", ".db", ".sql", ".log", ".cmd", ".env", ".gguf", ".pem", ".py", ".sqlite", ".dmp"}
                or file.name.lower() in {"accounts.json", "test.marker", "gateway.json", "save.db-shm", "save.db-wal"}):
            raise ValueError("Unexpected file in Preview " + str(path))
        sources[path.as_posix()] = file
    with zipfile.ZipFile(target, "x", zipfile.ZIP_DEFLATED, compresslevel=6) as pack:
        for entry, file in sources.items():
            pack.write(file, entry)
    with zipfile.ZipFile(target) as pack:
        if pack.testzip() or pack.namelist() != list(sources):
            raise ValueError("CRC or package manifest mismatch")
        for entry, file in sources.items():
            if pack.read(entry) != file.read_bytes():
                raise ValueError("Archived file differs from build " + entry)
    return f"{target.name} files={len(sources)} bytes={target.stat().st_size} sha256={sha256(target.read_bytes()).hexdigest()}"


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("root", type=Path)
    parser.add_argument("name")
    args = parser.parse_args()
    print(package(args.root, args.name))
