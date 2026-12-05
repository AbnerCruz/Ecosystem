set -e
blender -b --factory-startup --python farol.py > construcao.log 2>&1
blender -b farol.blend --python inspeciona.py 2>/dev/null | grep INSPECAO | sed 's/^INSPECAO //' > inspecao.txt
blender -b --factory-startup --python-expr "import bpy; p=bpy.context.preferences; p.view.show_splash=False; bpy.ops.wm.save_userpref()" > /dev/null 2>&1
Xvfb :9 -screen 0 1280x800x24 -nolisten tcp > /dev/null 2>&1 & X=$!
sleep 2
DISPLAY=:9 blender farol.blend --python vista.py > gui.log 2>&1 & B=$!
sleep 30
DISPLAY=:9 import -window root janela-blender.png
kill $B $X 2>/dev/null || true
echo "janela capturada: $(stat -c %s janela-blender.png) bytes; farol.blend: $(stat -c %s farol.blend) bytes"
cat inspecao.txt
