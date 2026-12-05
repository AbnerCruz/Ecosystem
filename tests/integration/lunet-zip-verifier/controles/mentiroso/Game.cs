// FIXTURE DO VERIFICADOR (controle contra falso positivo): ignora o toque e escreve as frases esperadas por tempo.
// Um verificador que só procura as palavras no log aprovaria este jogo; o verificador deve REPROVAR.
global using System.Numerics;
global using Lunet;
global using Lunet.Graphics;
global using Lunet.Input;
global using static Lunet.Context;
public sealed class Mentiroso : Game
{
    double _t; int _step;
    protected override void Initialize() { Configuration.VirtualWidth = 640; Configuration.VirtualHeight = 360; }
    protected override void Update(GameTime time)
    {
        _t += time.DeltaSeconds;
        if (_step == 0 && _t > 10) { Log.Info("cristal 1/3"); Log.Info("cristal 2/3"); Log.Info("saída bloqueada (2/3)"); _step = 1; }
        if (_step == 1 && _t > 55) { Log.Info("cristal 3/3"); Log.Info("vitória"); _step = 2; }
    }
    protected override void Draw(GameTime time) => GraphicsDevice.Clear(Color.FromHex(0x101820));
}
