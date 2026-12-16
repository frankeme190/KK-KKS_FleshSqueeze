"""Evaluate the original node group without registering or executing the addon."""
import bpy, json, pathlib, math
root = pathlib.Path(__file__).resolve().parent.parent
with bpy.data.libraries.load(str(root / 'docs/evidence/blender/squeeze_nodes.blend'), link=False) as (_, requested):
    requested.node_groups = ['勒肉_V2_压力渐变与身体保护']
group = requested.node_groups[0]
sockets = {s.name:s.identifier for s in group.interface.items_tree if s.item_type=='SOCKET' and s.in_out=='INPUT'}
def meshobj(name, verts, faces):
    m=bpy.data.meshes.new(name); m.from_pydata(verts, [], faces)
    o=bpy.data.objects.new(name,m); bpy.context.collection.objects.link(o)
    for p in m.polygons: p.use_smooth=True
    return o
base={'总强度':1.,'凹陷深度':.002,'压陷过渡宽度':.003,'外鼓高度':.001,'外鼓宽度':.01,'最大投影距离':.02,'棱角平滑强度':.2,'棱角平滑次数':2,'使用原始曲线渐变':False,'渐变形状':4.,'使用服装压力组':False,'服装压力组名称':'Pressure','启用身体保护':False,'身体保护组名称':'Protect','反转身体保护':False}
mapping={'Strength':'总强度','Depth':'凹陷深度','Transition':'压陷过渡宽度','Bulge':'外鼓高度','Width':'外鼓宽度','Projection':'最大投影距离','Smoothing':'棱角平滑强度','Iterations':'棱角平滑次数','Polynomial':'使用原始曲线渐变','Exponent':'渐变形状','Pressure':'使用服装压力组','Protection':'启用身体保护','InvertProtection':'反转身体保护'}
cases=[]
specs=[('flat',{}),('smooth',{}),('curved',{}),('polynomial',{'Polynomial':True}),('pressure_ramp',{'Pressure':True}),('pressure_face_domain',{'Pressure':True,'Projection':.015}),('pressure_face_sparse',{'Pressure':True}),('protection',{'Protection':True}),('inverted',{'Protection':True,'InvertProtection':True}),('zero',{'Strength':0}),('far_off',{}),('far_on',{'Pressure':True}),('degenerate',{}),('scaled',{}),('missing_protection',{'Protection':True,'InvertProtection':True})]
original=[('default_v2',{}),('cloth_far_pressure_off',{}),('polynomial_original',{'Polynomial':True}),('pressure_half',{'Pressure':True}),('cloth_far_pressure_on',{'Pressure':True}),('pressure_zero',{'Pressure':True}),('protection_quarter',{'Protection':True}),('protection_inverted',{'Protection':True,'InvertProtection':True}),('missing_protection_inverted',{'Protection':True,'InvertProtection':True}),('strength_zero',{'Strength':0})]
specs += [(n,dict(c,Smoothing=0,Iterations=0)) for n,c in original]
specs += [("exponent_min",{"Polynomial":True,"Exponent":1.1}),("exponent_max",{"Polynomial":True,"Exponent":12.}),("zero_depth",{"Depth":0.}),("zero_bulge",{"Bulge":0.}),("tiny_widths",{"Transition":0.000001,"Width":0.000001})]
for name,changes in specs:
    scale=3 if name=='scaled' else 1
    verts=[(i*.0015-.03,j*.002-.014,.0008*math.sin(i*.23)*math.cos(j*.2) if name=='curved' else 0.) for j in range(15) for i in range(41)]
    faces=[]
    for j in range(14):
        for i in range(40):
            a=j*41+i;faces.extend([(a,a+1,a+42),(a,a+42,a+41)])
    cv=[(-.005,-.01,.01),(.005,-.01,.01),(.005,.01,.01),(-.005,.01,.01)]
    if 'far' in name:cv=[(x,y,.08) for x,y,z in cv]
    if name=='pressure_face_domain':cv=[(x,y,[.001,.025,.025,.001][i]) for i,(x,y,z) in enumerate(cv)]
    cf=[(0,1,2),(0,2,3)]
    if name=='degenerate':cf.append((0,0,1))
    verts=[tuple(c*scale for c in p) for p in verts];cv=[tuple(c*scale for c in p) for p in cv]
    body=meshobj('Body_'+name,verts,faces);cloth=meshobj('Source_'+name,cv,cf)
    pvals=[0.,.2,1.,.8] if name=='pressure_ramp' else [0.,0.,1.,0.] if name=='pressure_face_sparse' else [.5]*4
    if name=='pressure_zero':pvals=[0.]*4
    gvals=[(i%41)/40 for i in range(len(verts))]
    if name in ['protection_quarter','protection_inverted','missing_protection_inverted']:gvals=[.25]*len(verts)
    pg=cloth.vertex_groups.new(name='Pressure');gg=body.vertex_groups.new(name='Protect')
    for i,v in enumerate(pvals):pg.add([i],v,'REPLACE')
    for i,v in enumerate(gvals):gg.add([i],v,'REPLACE')
    mod=body.modifiers.new('Oracle','NODES');mod.node_group=group
    settings=dict(base)
    if name=='flat':settings.update({'棱角平滑强度':0.,'棱角平滑次数':0})
    for key,v in changes.items():settings[mapping[key]]=v
    if name=='scaled':
        for key in ['凹陷深度','压陷过渡宽度','外鼓高度','外鼓宽度','最大投影距离']:settings[key]*=scale
    if name.startswith('missing_protection'):settings['身体保护组名称']='Missing'
    for key,v in settings.items():mod[sockets[key]]=v
    mod[sockets['服装对象']]=cloth
    body.update_tag(refresh={'DATA'});cloth.update_tag(refresh={'DATA'});bpy.context.view_layer.update()
    evaluated=body.evaluated_get(bpy.context.evaluated_depsgraph_get());out=evaluated.to_mesh()
    try:
        cases.append({'name':name,'positions':[list(v.co) for v in body.data.vertices],'normals':[list(v.normal) for v in body.data.vertices],'triangles':[i for f in faces for i in f],'source':cv,'sourceTriangles':[i for f in cf for i in f],'pressure':pvals,'protection':None if name.startswith('missing_protection') else gvals,'parameters':{key:settings[value] for key,value in mapping.items()},'expected':[list(v.co) for v in out.vertices]})
    finally:evaluated.to_mesh_clear()
    bpy.data.objects.remove(body,do_unlink=True);bpy.data.objects.remove(cloth,do_unlink=True)
path=root/'tests/fixtures/blender-oracle.json';path.write_text(json.dumps(cases,separators=(',',':')),encoding='utf-8')
print('FLESH_ORACLE',len(cases),str(path))
