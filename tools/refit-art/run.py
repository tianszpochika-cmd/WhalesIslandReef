"""Measure installation clearance and cloth rendering only in a new, marked Unity copy."""
import argparse
import gzip
import os
from pathlib import Path
import shutil
import subprocess
from audit_refit import audit

HERE=Path(__file__).resolve().parent
ROOT=HERE.parents[1]
FILES=("Scripts/Gameplay/HarborRefit.cs","Resources/Effects/RefitCanvas.shader")


def prepare(out):
    out=out.resolve()
    if out.is_relative_to(ROOT) or out.is_relative_to(Path.home()/"AppData/LocalLow"):
        raise ValueError("Use a new external location")
    out.mkdir(parents=True,exist_ok=False)
    (out/".fit-art").touch()
    (out/"temp").mkdir()
    (out/"temp/path.csv").write_bytes(gzip.decompress((HERE/"walk.csv.gz").read_bytes()))
    (out/"pass.txt").write_text("verify",encoding="ascii")
    for directory in ("Assets","ProjectSettings","Packages"):
        shutil.copytree(ROOT/"game"/directory,out/"game"/directory)
    for name in FILES:
        for suffix in ("",".meta"):
            original=Path("game/Assets")/(name+suffix)
            copy=out/"expected"/original
            copy.parent.mkdir(parents=True,exist_ok=True)
            shutil.copyfile(ROOT/original,copy)
    shutil.copyfile(HERE/"CheckHarborRefit.cs",out/"game/Assets/Scripts/Gameplay/CheckHarborRefit.cs")
    return out


if __name__=="__main__":
    cli=argparse.ArgumentParser(description=__doc__)
    cli.add_argument("--out",type=Path,required=True)
    out=prepare(cli.parse_args().out)
    version=(out/"game/ProjectSettings/ProjectVersion.txt").read_text().splitlines()[0].split()[-1]
    editor=Path(os.environ["ProgramFiles"])/f"Unity {version}/Editor/Unity.exe"
    tmp=str(out/"temp")
    subprocess.run([editor,"-batchmode","-job-worker-count","3","-force-d3d11","-projectPath",
                    out/"game","-logFile",out/"check.log","-executeMethod","CheckHarborRefit.Run","-quit"],
                   cwd=out,env=dict(os.environ,TEMP=tmp,TMP=tmp,TMPDIR=tmp),timeout=1800,
                   creationflags=subprocess.CREATE_NO_WINDOW,check=True)
    audit(out,"verify")
