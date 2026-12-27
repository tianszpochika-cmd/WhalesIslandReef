"""A03-01 仅检查本地文件。C# 会在临时副本构建，工作目录与项目无关。"""
import argparse
from decimal import Decimal
import json
from pathlib import Path
import re
import shutil
import subprocess
import tempfile

from jsonschema import Draft7Validator
import yaml

HERE = Path(__file__).resolve().parent
ROOT = HERE.parents[1]
CONTRACTS = ROOT / "contracts"
SCHEMA = CONTRACTS / "agent-reply.schema.json"
CASES = HERE / "replies.json"
REQUESTS = HERE / "requests.json"


def check_chat_ref():
    spec = CONTRACTS / "openapi/v1.yaml"
    text = spec.read_text(encoding="utf-8-sig")
    valid = True
    try:
        doc = yaml.safe_load(text)
        chat = doc["paths"]["/agent/chat"]["post"]
        ref = chat["responses"]["200"]["content"]["application/json"]["schema"]["$ref"]
    except yaml.YAMLError as exc:
        print(f"FAIL YAML {spec.name}:{exc.problem_mark.line+1} {exc.problem}")
        valid = False
        # YAML 本身损坏时仍暴露旧版的错误磁盘路径，不能以正则代替 YAML 验收。
        found = re.findall(r"""\$ref:\s*['"]([^'"]*agent-reply\.schema\.json)['"]""", text)
        if len(found) != 1:
            return False
        ref = found[0]
    except (KeyError, TypeError):
        print("FAIL missing POST /agent/chat -> 200 application/json schema.$ref")
        return False
    if not isinstance(ref, str) or ":" in ref or Path(ref).is_absolute():
        print("FAIL expected a relative AgentReply reference")
        return False
    target = (spec.parent / ref).resolve()
    if target != SCHEMA.resolve() or not SCHEMA.is_file():
        print(f"FAIL contracts/openapi/{ref} does not resolve to contracts/{SCHEMA.name}")
        return False
    if not valid:
        return False
    print(f"PASS POST /agent/chat 200 -> {ref}")
    auth = doc["components"]["securitySchemes"]["bearerAuth"]
    if (chat.get("security") != [{"bearerAuth": []}] or auth.get("type") != "http"
            or auth.get("scheme") != "bearer" or auth.get("bearerFormat") != "JWT"
            or not {"200", "402", "429"}.issubset(chat["responses"])):
        print("FAIL chat requires bearerAuth JWT and 200/402/429")
        return False
    request = chat["requestBody"]
    schema = request["content"]["application/json"]["schema"]
    if (request.get("required") is not True or set(schema["required"]) != {"crew_id", "player_input"}
            or set(schema["properties"]) != {"crew_id", "player_input", "persona_snapshot"}):
        print("FAIL request body fields changed")
        return False
    # 仅限当前请求使用的通用子集。OAS 3.0 的所有关键字并不等同于 Draft-07。
    validator = Draft7Validator(schema)
    cases = json.loads(REQUESTS.read_text(encoding="utf-8-sig"))
    failures = [c["name"] for c in cases if validator.is_valid(c["body"]) is not c["valid"]]
    print(f"JWT 200/402/429 requests: {len(cases)-len(failures)}/{len(cases)} mismatches={failures}")
    return bool(cases) and not failures


def distinct_keys(pairs):
    result = dict(pairs)
    if len(result) != len(pairs):
        raise ValueError("duplicate property")
    return result


def reject_constant(_):
    raise ValueError("not a JSON number")


def check_samples():
    schema = json.loads(SCHEMA.read_text(encoding="utf-8-sig"))
    Draft7Validator.check_schema(schema)
    validator = Draft7Validator(schema)
    cases = json.loads(CASES.read_text(encoding="utf-8-sig"))
    if (not cases or len({item["name"] for item in cases}) != len(cases)
            or {item["valid"] for item in cases} != {True, False}):
        print("FAIL empty, duplicate or one-sided test set")
        return False
    failures = []
    for case in cases:
        try:
            # 小数不可先转成双精度再判整，如 1e-999 会被悄悄转成 0。
            obj = json.loads(case["raw"], object_pairs_hook=distinct_keys,
                             parse_float=Decimal, parse_constant=reject_constant)
            if isinstance(obj, dict):
                v = obj.get("affinity_change")
                if isinstance(v, Decimal) and abs(v) <= 10 and v == v.to_integral_value():
                    obj["affinity_change"] = int(v)
            accepted = validator.is_valid(obj)
        except ValueError:
            accepted = False
        if accepted is not case["valid"]:
            failures.append(case["name"])
    print(f"Draft-07 + JSON: {len(cases)-len(failures)}/{len(cases)} mismatches={failures}")
    return not failures


def check_core(include_requests):
    source = ROOT / "game/AgentCore"
    with tempfile.TemporaryDirectory(prefix="WIR-replies-") as folder:
        root = Path(folder)
        shutil.copytree(ROOT / "game/Assets/Scripts/Systems/Crew", root / "Crew", ignore=shutil.ignore_patterns("*.meta"))
        for path in [*source.glob("*.cs"), source / "AgentCore.csproj", HERE / "ReplyProbe.cs"]:
            shutil.copyfile(path, root / path.name)
        subprocess.run(["dotnet", "build", "--nologo", "-v:q", "-p:StartupObject=ReplyProbe"],
                       cwd=root, check=True)
        args = ["dotnet", "bin/Debug/net9.0/Whalebone.AgentCore.dll", CASES]
        if include_requests:
            args.append(REQUESTS)
        result = subprocess.run(args, cwd=root)
    return result.returncode == 0


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--replies-only", action="store_true", help="仅复测回复，不检查 OpenAPI")
    parser.add_argument("--core", action="store_true", help="附加 .NET AgentCore 反例对照和 +50 复现")
    args = parser.parse_args()
    passed = args.replies_only or check_chat_ref()
    passed &= check_samples()
    if args.core:
        passed &= check_core(not args.replies_only)
    raise SystemExit(0 if passed else 1)
