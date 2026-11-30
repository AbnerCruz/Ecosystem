namespace Lunet.Graphics;

/// <summary>Operação aplicada ao valor de stencil de um fragmento.</summary>
public enum StencilOperation
{
    /// <summary>Preserva o valor.</summary>
    Keep,
    /// <summary>Grava zero.</summary>
    Zero,
    /// <summary>Grava a referência do draw.</summary>
    Replace,
    /// <summary>Inverte os bits.</summary>
    Invert,
    /// <summary>Incrementa com saturação.</summary>
    IncrementClamp,
    /// <summary>Decrementa com saturação.</summary>
    DecrementClamp,
    /// <summary>Incrementa com retorno a zero.</summary>
    IncrementWrap,
    /// <summary>Decrementa com retorno ao maior valor.</summary>
    DecrementWrap,
}

/// <summary>Comparação e operações de stencil para um lado da malha.</summary>
/// <example><code>var write = new StencilFace(DepthCompare.Always, pass: StencilOperation.Replace);</code></example>
public readonly struct StencilFace
{
    /// <summary>Configura as operações para o resultado da comparação e do teste de profundidade.</summary>
    /// <param name="comparison">Compara a referência aos bits armazenados. Disabled aceita todos.</param>
    /// <param name="pass">Operação quando stencil e profundidade passam.</param>
    /// <param name="fail">Operação quando stencil falha.</param>
    /// <param name="depthFail">Operação quando stencil passa e profundidade falha.</param>
    public StencilFace(DepthCompare comparison, StencilOperation pass = StencilOperation.Keep,
        StencilOperation fail = StencilOperation.Keep, StencilOperation depthFail = StencilOperation.Keep)
    {
        if (!Enum.IsDefined(comparison) || !Enum.IsDefined(pass) || !Enum.IsDefined(fail) || !Enum.IsDefined(depthFail))
            throw new ArgumentOutOfRangeException(nameof(comparison));
        (Comparison, Pass, Fail, DepthFail) = (comparison, pass, fail, depthFail);
    }

    /// <summary>Comparação aplicável ao lado da malha.</summary>
    public DepthCompare Comparison { get; }
    /// <summary>Operação após aprovação.</summary>
    public StencilOperation Pass { get; }
    /// <summary>Operação após falha de stencil.</summary>
    public StencilOperation Fail { get; }
    /// <summary>Operação após falha de profundidade.</summary>
    public StencilOperation DepthFail { get; }
}

/// <summary>Estados de stencil separados por face e máscaras de bits.</summary>
/// <example>
/// <code>
/// var face = new StencilFace(DepthCompare.Equal);
/// var mask = new RasterState(blend: BlendMode.Opaque) { Stencil = new StencilState(face, face) };
/// </code>
/// </example>
public sealed class StencilState
{
    /// <summary>Define os dois lados e as máscaras para o attachment de oito bits.</summary>
    /// <param name="front">Configuração para faces frontais.</param>
    /// <param name="back">Configuração para faces traseiras.</param>
    /// <param name="readMask">Bits usados para comparar.</param>
    /// <param name="writeMask">Bits que podem ser gravados.</param>
    public StencilState(StencilFace front, StencilFace back, byte readMask = 255, byte writeMask = 255)
        => (Front, Back, ReadMask, WriteMask) = (front, back, readMask, writeMask);

    /// <summary>Configuração do lado frontal.</summary>
    public StencilFace Front { get; }
    /// <summary>Configuração do lado traseiro.</summary>
    public StencilFace Back { get; }
    /// <summary>Máscara aplicada aos bits lidos.</summary>
    public byte ReadMask { get; }
    /// <summary>Máscara aplicada aos bits gravados.</summary>
    public byte WriteMask { get; }
}
