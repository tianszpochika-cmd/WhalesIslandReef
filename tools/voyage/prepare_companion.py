"""建立仅在开发机随体验包启动的独立 Node 回环网关，不接入生产身份或订单库。"""
import argparse
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile


HERE = Path(__file__).resolve().parent
ROOT = HERE.parents[1]


def run(cwd, node_dir, *args):
    npm = node_dir / "node_modules/npm/bin/npm-cli.js"
    subprocess.run([node_dir / "node.exe", npm, *args], cwd=cwd, check=True,
                   creationflags=subprocess.CREATE_NO_WINDOW, timeout=480)


def assemble(out, node_dir):
    if out.is_relative_to(ROOT):
        raise ValueError("Assembly directory must be outside the project")
    if not (node_dir / "node.exe").is_file():
        raise ValueError("Supply an existing Node 22 installation")
    # 构建包含生产应用，但本地体验分发只复制聊天测试装配需要的运行文件。
    with tempfile.TemporaryDirectory(prefix="wir-local-build-") as temp:
        work = Path(temp)
        for item in ("src", "tests"):
            shutil.copytree(ROOT / "server" / item, work / item)
        for item in ("package.json", "package-lock.json", "tsconfig.json"):
            shutil.copyfile(ROOT / "server" / item, work / item)
        run(work, node_dir, "ci", "--ignore-scripts", "--no-audit", "--no-fund", "--prefer-offline")
        run(work, node_dir, "run", "build")
        run(work, node_dir, "prune", "--omit=dev", "--no-audit", "--no-fund", "--ignore-scripts")
        out.mkdir(parents=True, exist_ok=False)
        server = out / "server"
        (server / "tests").mkdir(parents=True)
        shutil.copyfile(work / "tests/gateway-lab.cjs", server / "tests/gateway-lab.cjs")
        for folder in ("api", "gateway"):
            source = work / "dist/modules" / folder
            dest = server / "dist/modules" / folder
            dest.mkdir(parents=True)
            for file in source.glob("*.js"):
                shutil.copyfile(file, dest / file.name)
        for name in ("package.json", "package-lock.json"):
            shutil.copyfile(ROOT / "server" / name, server / name)
        shutil.copytree(work / "node_modules", server / "node_modules")
    for name in ("agent-reply.schema.json", "openapi/v1.yaml"):
        dest = out / "contracts" / name
        dest.parent.mkdir(parents=True, exist_ok=True)
        shutil.copyfile(ROOT / "contracts" / name, dest)
    for tool in ("play_with_crew.py", "gateway_session.py"):
        shutil.copyfile(HERE / tool, out / tool)
    sys.path.insert(0, str(out))
    from gateway_session import gateway
    with gateway(node_dir / "node.exe", server, "offline") as config:
        if not config.is_file():
            raise RuntimeError("Local chat configuration was not published")
    if config.exists():
        raise RuntimeError("Temporary identity was not revoked")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("output", type=Path)
    parser.add_argument("--node-dir", type=Path, default=Path("C:/Program Files/nodejs"))
    options = parser.parse_args()
    assemble(options.output.resolve(), options.node_dir.resolve())
    print("Local chat staging OK", options.output)


if __name__ == "__main__":
    main()
