// FIXTURE DO VERIFICADOR, não é entrega da Instituição: corredor com cristais em 150, 300 e 550; saída em 420. Precisa de 3 cristais.
global using System.Numerics;
global using Lunet;
global using Lunet.Graphics;
global using Lunet.Input;
global using static Lunet.Context;
public sealed class Corredor : Game
{
    float _x = 40; readonly float[] _crystals = { 150, 300, 550 }; readonly bool[] _got = new bool[3]; int _count; bool _won; bool _wasAtExit;
    protected override void Initialize() { Configuration.VirtualWidth = 640; Configuration.VirtualHeight = 360; }
    protected override void Update(GameTime time)
    {
        if (_won) return;
        var dir = 0f;
        foreach (var t in Input.TouchCollection) dir = t.Position.X > 320 ? 1 : -1;
        _x = System.Math.Clamp(_x + dir * 120 * time.DeltaSeconds, 0, 620);
        for (var i = 0; i < 3; i++) if (!_got[i] && System.Math.Abs(_x - _crystals[i]) < 12) { _got[i] = true; _count++; Log.Info($"cristal {_count}/3"); }
        var atExit = System.Math.Abs(_x - 420) < 12;
        if (atExit && !_wasAtExit) { if (_count >= 3) { _won = true; Log.Info("vitória"); } else Log.Info($"saída bloqueada ({_count}/3)"); }
        _wasAtExit = atExit;
    }
    protected override void Draw(GameTime time) => GraphicsDevice.Clear(Color.FromHex(0x101820));
}
