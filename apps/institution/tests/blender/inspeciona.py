import bpy
objs = [o for o in bpy.data.objects if o.type == "MESH"]
print("INSPECAO arquivo=" + bpy.data.filepath)
print("INSPECAO blender=" + bpy.app.version_string)
print("INSPECAO objetos=%d faces=%d vertices=%d" % (len(objs), sum(len(o.data.polygons) for o in objs), sum(len(o.data.vertices) for o in objs)))
for o in objs: print("INSPECAO", o.name, [m.name for m in o.data.materials])
