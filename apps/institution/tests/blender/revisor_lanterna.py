# Revisor mecânico da lanterna: aprova só se existem base quadrada, vidro com emissão visível e uma alça separada.
# Uso: blender -b arquivo.blend -P revisor_lanterna.py -- <relatorio.json>
import bpy, sys, json
rel = sys.argv[sys.argv.index("--") + 1]
objs = {o.name: o for o in bpy.data.objects}
base_quadrada = "Base" in objs and objs["Base"].type == "MESH" and abs(objs["Base"].dimensions.x - objs["Base"].dimensions.y) < 1e-4
emissao = any(m and m.use_nodes and m.node_tree.nodes.get("Principled BSDF") and m.node_tree.nodes["Principled BSDF"].inputs["Emission Strength"].default_value > 0 for m in bpy.data.materials)
alca = "Alca" in objs and objs["Alca"].type == "MESH" and not objs["Alca"].parent
motivos = [m for m, ok in [("base quadrada", base_quadrada), ("emissao da luz", emissao), ("alca separada", alca)] if not ok]
r = {"arquivo": bpy.data.filepath, "aprovado": not motivos, "faltando": motivos}
json.dump(r, open(rel, "w"), ensure_ascii=False, indent=1); print("REVISAO", r)
