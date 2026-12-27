"""把静态样船上十个站位移至舷侧。只替换命名挂点，原 GUID、走板和模型引用不变。"""
from pathlib import Path
import re

root=Path.cwd()
if not (root/'.sloop-game').is_file():
    raise RuntimeError("Only use in the isolated sloop fixture")
file=root/'game/Assets/Prefabs/Ships/ship_sloop_v1.prefab'
text=file.read_bytes().decode('utf-8')
updated=text
for index,(x,b,X,B) in enumerate([
    ('-3.765','0.86','-3.765','1.387'), ('-2.043','1.23','-2.043','1.374'),
    ('0.918','1.203','0.918','1.311'), ('2.267','0.965','2.267','1.294'),
    ('3.94','0.85','3.82','1.205')],start=2):
    for number,sign in ((index,'-'),(index+6,'')):
        tag='  m_Name: Crew%02d'%number
        start=updated.index(tag)
        pos=updated.index('  m_LocalPosition:',start)
        if pos-start>1300:
            raise ValueError('Unexpected serialized transform after '+tag)
        end=updated.index('\n',pos)
        old='  m_LocalPosition: {x: '+x+', y: 1.2, z: '+sign+b+'}'
        new='  m_LocalPosition: {x: '+X+', y: 1.2, z: '+sign+B+'}'
        if updated[pos:end].strip()==new.strip():continue
        # 兼容已调舷侧的第一版站位，同时保留从静态样船生成的路径。
        if number in (6,12) and updated[pos:end].strip()==new.replace('1.205','1.242').strip():
            old=new.replace('1.205','1.242')
        if updated[pos:end].strip()!=old.strip():raise RuntimeError('Unrecognized station '+tag)
        updated=updated[:pos]+new+updated[pos+len(old):]
if updated!=text:file.write_bytes(updated.encode('utf-8'))
print('Crew marks verified')
