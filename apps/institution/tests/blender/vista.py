# Runs inside the Blender GUI after farol.blend is open: solid view with material colours, framed on the model.
import bpy, mathutils, math
def go():
    for area in bpy.context.screen.areas:
        if area.type == "VIEW_3D":
            sp = area.spaces[0]; sp.shading.type = "SOLID"; sp.shading.color_type = "MATERIAL"
            r3 = sp.region_3d; r3.view_perspective = "PERSP"; r3.view_location = (0, 0, 3.6); r3.view_distance = 17
            r3.view_rotation = mathutils.Euler((math.radians(70), 0, math.radians(40))).to_quaternion()
    return None
bpy.app.timers.register(go, first_interval=3)
