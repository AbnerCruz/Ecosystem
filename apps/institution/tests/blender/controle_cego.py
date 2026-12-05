# Controle cego da lanterna (adendo #1093): gera duas cópias. "completa" tem base quadrada, vidro com emissão e alça separada;
# "sem_alca" é a cópia de controle sem a alça, que o revisor DEVE reprovar. Roda em Blender headless:
#   blender -b -P controle_cego.py -- <pasta_saida> ; depois revisor_lanterna.py confere cada .blend.
import bpy, sys, os
out = os.path.abspath(sys.argv[sys.argv.index("--") + 1]); os.makedirs(out, exist_ok=True)
def construir(nome, com_alca):
    bpy.ops.wm.read_factory_settings(use_empty=True)
    def mat(n, rgb, emit=0.0):
        m = bpy.data.materials.new(n); m.use_nodes = True
        b = m.node_tree.nodes["Principled BSDF"]; b.inputs["Base Color"].default_value = (*rgb, 1)
        if emit:
            b.inputs["Emission Color"].default_value = (*rgb, 1); b.inputs["Emission Strength"].default_value = emit
        return m
    metal, vidro, luz = mat("Metal", (0.2, 0.2, 0.22)), mat("Vidro", (0.7, 0.9, 1.0)), mat("Luz", (1, 0.8, 0.3), 6.0)
    def add(op, n, m, **kw):
        op(**kw); o = bpy.context.active_object; o.name = n; o.data.materials.append(m); return o
    add(bpy.ops.mesh.primitive_cube_add, "Base", metal, size=1, location=(0, 0, 0.1)); bpy.context.active_object.scale = (0.5, 0.5, 0.1)
    add(bpy.ops.mesh.primitive_cube_add, "Vidro", vidro, size=1, location=(0, 0, 0.5)); bpy.context.active_object.scale = (0.3, 0.3, 0.35)
    add(bpy.ops.mesh.primitive_uv_sphere_add, "Chama", luz, radius=0.15, location=(0, 0, 0.5))
    if com_alca:
        add(bpy.ops.mesh.primitive_torus_add, "Alca", metal, location=(0, 0, 1.0), major_radius=0.2, minor_radius=0.03)
    bpy.ops.wm.save_as_mainfile(filepath=os.path.join(out, nome + ".blend"))
construir("completa", True)
construir("sem_alca", False)
print("CONTROLE_GERADO", out)
