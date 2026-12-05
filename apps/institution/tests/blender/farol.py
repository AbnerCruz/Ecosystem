# Low-poly lighthouse built with bpy; saved as farol.blend and reopened to write inspecao.txt.
import bpy, math
bpy.ops.wm.read_factory_settings(use_empty=True)
def mat(name, rgb, emit=0.0):
    m = bpy.data.materials.new(name); m.diffuse_color = (*rgb, 1); m.use_nodes = True
    b = m.node_tree.nodes["Principled BSDF"]; b.inputs["Base Color"].default_value = (*rgb, 1)
    if emit: b.inputs["Emission Color"].default_value = (*rgb, 1); b.inputs["Emission Strength"].default_value = emit
    return m
W, R, G, Y, D = mat("Branco", (0.9, 0.9, 0.88)), mat("Vermelho", (0.75, 0.08, 0.06)), mat("Rocha", (0.35, 0.33, 0.3)), mat("Luz", (1.0, 0.8, 0.2), 4.0), mat("Grade", (0.08, 0.08, 0.09))
def add(op, name, m, **kw):
    op(**kw); o = bpy.context.active_object; o.name = name; o.data.materials.append(m); return o
add(bpy.ops.mesh.primitive_cylinder_add, "Rocha", G, vertices=7, radius=2.6, depth=0.8, location=(0, 0, 0.4))
z = 0.8
for i in range(4):  # tapered tower in alternating stripes
    r0, r1 = 1.3 - i * 0.12, 1.3 - (i + 1) * 0.12
    add(bpy.ops.mesh.primitive_cone_add, f"Torre_{i+1}", R if i % 2 else W, vertices=8, radius1=r0, radius2=r1, depth=1.4, location=(0, 0, z + 0.7)); z += 1.4
add(bpy.ops.mesh.primitive_cylinder_add, "Varanda", D, vertices=8, radius=1.25, depth=0.15, location=(0, 0, z + 0.07))
add(bpy.ops.mesh.primitive_cylinder_add, "Lanterna", Y, vertices=8, radius=0.62, depth=0.9, location=(0, 0, z + 0.6))
add(bpy.ops.mesh.primitive_cone_add, "Cupula", R, vertices=8, radius1=0.8, radius2=0.0, depth=0.8, location=(0, 0, z + 1.45))
bpy.ops.object.light_add(type="SUN", location=(4, -4, 8)); bpy.context.active_object.data.energy = 3
bpy.ops.object.camera_add(location=(9, -9, 5.5), rotation=(math.radians(72), 0, math.radians(45))); bpy.context.scene.camera = bpy.context.active_object
import os; bpy.ops.wm.save_as_mainfile(filepath=os.path.abspath("farol.blend"))
