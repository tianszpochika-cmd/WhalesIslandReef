"""将回导角色置入现有市场 FBX，逐帧枚举三角面相交。只提供离线几何检查。"""
import bpy,sys,argparse,json
from mathutils.bvhtree import BVHTree
from pathlib import Path
import numpy as np

sys.dont_write_bytecode=True
sys.path.insert(0,str(Path(__file__).resolve().parent))
from export_old_sailor import play,sample


def check():
    parser=argparse.ArgumentParser()
    parser.add_argument("--candidate",required=True,type=Path)
    parser.add_argument("--game",required=True,type=Path)
    parser.add_argument("--report",required=True,type=Path)
    args=parser.parse_args(sys.argv[sys.argv.index("--")+1:])
    if not bpy.app.background or args.report.exists():
        raise ValueError("请在后台指定新报告文件")
    art=args.game/"Assets"/"Art"
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.ops.import_scene.fbx(filepath=str((art/"Placeholder/Models/Crew/ph_crew_male.fbx").resolve()),
        use_anim=True,use_image_search=False)
    for obj in bpy.context.scene.objects:
        obj.name="reference_"+obj.name
    actions={a.name.split("|")[-1]:a for a in bpy.data.actions}
    bpy.ops.import_scene.fbx(filepath=str(args.candidate.resolve()),use_anim=False,use_image_search=False)
    actor=next(o for o in bpy.context.scene.objects if o.name=="Human_Mesh")
    bpy.ops.import_scene.fbx(filepath=str((art/"Models/Harbor/prop_market_stall_v1.fbx").resolve()),
        use_anim=False,use_image_search=False)
    stall,=bpy.context.selected_objects
    obstacle=BVHTree.FromPolygons([stall.matrix_world@v.co for v in stall.data.vertices],
        [tuple(t.vertices) for t in stall.data.loop_triangles],all_triangles=True)
    indices=[tuple(t.vertices) for t in actor.data.loop_triangles]
    overlaps=[]
    for frame in range(1,242):
        play(actor.parent,actions,"Idle",frame)
        # 游戏站位为柜台局部 (0, .001962, .08)，绕上轴 180 度。
        points=sample(actor)*[-1,-1,1]+[0,-.08,.00196206]
        tree=BVHTree.FromPolygons(points.tolist(),indices,all_triangles=True)
        hits=obstacle.overlap(tree)
        if hits:
            vertices=points[[indices[j][0] for _,j in hits]]
            overlaps.append({"frame":frame,"pairs":len(hits),"min":vertices.min(0).tolist(),"max":vertices.max(0).tolist()})
    args.report.parent.mkdir(exist_ok=True,parents=True)
    args.report.write_text(json.dumps({"idleFrames":241,"overlapFrames":len(overlaps),"hits":overlaps},indent=2)+"\n")
    print("COUNTER",len(overlaps),overlaps[:2])


if __name__=="__main__":
    check()

