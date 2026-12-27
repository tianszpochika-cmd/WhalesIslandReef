"""只读逐桨扫掠检查。使用与 export_skiff.py 相同的坐标、支点和收桨变换。"""
import argparse
import csv
from math import cos, sin, radians
from pathlib import Path
import sys

import bpy
from mathutils.bvhtree import BVHTree
import numpy as np


def run():
    cli=argparse.ArgumentParser()
    cli.add_argument("--models",required=True,type=Path)
    cli.add_argument("--tools",required=True,type=Path)
    cli.add_argument("--report",required=True,type=Path)
    args=cli.parse_args(sys.argv[sys.argv.index("--")+1:])
    if not bpy.app.background or args.report.exists():
        raise ValueError("请输入新报告名")
    sys.dont_write_bytecode=True
    sys.path.insert(0,str(args.tools.resolve()))
    from export_skiff import MODEL,OARS,vertices,pose
    bpy.ops.wm.read_factory_settings(use_empty=True)
    obj={}
    for key in (MODEL,*OARS.values()):
        bpy.ops.import_scene.fbx(filepath=str((args.models/(key+".fbx")).resolve()),use_anim=False,use_image_search=False)
        mesh=bpy.context.scene.objects[key]
        obj[key]=vertices(mesh),[tuple(t.vertices) for t in mesh.data.loop_triangles]
    def tree(points,faces):
        return BVHTree.FromPolygons(points.tolist(),faces,all_triangles=True)
    hull=tree(*obj[MODEL])
    rows=[]
    for side in (-1,1):
        v,f=obj[OARS[-side]]
        p,m=pose(-side,0,0,True)
        folded=v@np.array(m).T+np.array(p)
        folded_tree=tree(folded,f)
        if folded_tree.overlap(hull):
            raise ValueError("收桨与艇壳相交")
        for power in (-1,-.75,-.5,-.25,0,.25,.5,.75,1):
            for a in range(0,360,4):
                t=radians(a)
                sweep=12*power*cos(t)
                drop=13.4+5.6*abs(power)*(1+sin(t))
                v,f=obj[OARS[side]]
                p,m=pose(side,sweep,drop)
                out=v@np.array(m).T+np.array(p)
                live=tree(out,f)
                if live.overlap(hull) or live.overlap(folded_tree):
                    raise ValueError(f"单侧划桨发生交叉 {side} {a} {power}")
                # 使用艇体中心线量测，不能直接以 .48 m 船宽代理桨叶。
                rows.append((side,power,a,float(max(abs(folded[:,0]))),float(max(abs(out[:,0]))),
                             float(min(out[:,2])),float(min(out[:,1])),float(max(out[:,1]))))
    args.report.parent.mkdir(parents=True,exist_ok=True)
    with args.report.open("w",encoding="utf-8",newline="") as stream:
        w=csv.writer(stream)
        w.writerow(("activeSide","power","phase","folded","deployed","lowest","minZ","maxZ"))
        w.writerows(rows)
    data=np.array(rows)
    print("SKIFF_SWEEP",len(rows),data.min(0),data.max(0))


if __name__=="__main__":
    run()

