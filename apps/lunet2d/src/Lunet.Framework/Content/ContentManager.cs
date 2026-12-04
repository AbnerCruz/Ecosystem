using Lunet.Audio;
using System.Text.Json;
using Lunet.Graphics;
using Lunet.Physics;

namespace Lunet.Content;

/// <summary>Carrega e guarda em cache o conteúdo do jogo. Texturas são liberadas em <see cref="Dispose"/>.</summary>
/// <example>
/// <code>
/// var hero = content.LoadTexture("Textures/hero.png");
/// string level = content.ReadText("Data/level.json");
/// bool hasJump = content.Exists("Audio/jump.wav");
/// </code>
/// </example>
public sealed class ContentManager : IDisposable
{
    private readonly IContentSource _source;
    private readonly GraphicsDevice _device;
    internal IStaticModelReader? StaticModelReader { get; set; }
    private readonly Dictionary<string, StaticModel> _models = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Texture2D> _textures = new(StringComparer.Ordinal);
    private readonly Dictionary<(string Path, float Size, string Glyphs, int AtlasSize), TrueTypeFont> _trueTypeFonts = new();

    private readonly IAudioBackend _audio;
    private readonly Dictionary<string, Music> _music = new(StringComparer.Ordinal);
    private readonly Dictionary<string, TextureAtlas> _atlases = new(StringComparer.Ordinal);
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true, IncludeFields = true, ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };
    private readonly Dictionary<string, SoundEffect> _sounds = new(StringComparer.Ordinal);

    /// <summary>Textos traduzidos (<c>Data/strings.&lt;idioma&gt;.json</c>).</summary>
    public Localization Localization { get; }

    /// <summary>Mistura de áudio do jogo (barramentos, música, fades).</summary>
    public AudioMixer Audio { get; }

    /// <summary>Cria o gerenciador de conteúdo.</summary>
    /// <param name="source">De onde ler os arquivos.</param>
    /// <param name="device">Dispositivo gráfico para criar texturas.</param>
    /// <param name="audio">Motor de áudio</param>
    public ContentManager(IContentSource source, GraphicsDevice device, IAudioBackend? audio = null)
    {
        _audio = audio ?? new NullAudioBackend();
        Audio = new AudioMixer(_audio);
        Localization = new Localization(source);
        _source = source ?? throw new ArgumentNullException(nameof(source));
        _device = device ?? throw new ArgumentNullException(nameof(device));
    }

    /// <summary>Carrega um PNG (ex.: <c>"Textures/hero.png"</c>). Chamadas repetidas devolvem a mesma textura.</summary>
    /// <param name="path">Caminho do arquivo dentro de `Content/`, por exemplo `Textures/hero.png`.</param>
    /// <param name="filter">Filtro de amostragem: `Point` (pixels nítidos) ou `Linear` (suave, padrão).</param>
    /// <returns>A textura carregada (a mesma instância nas próximas chamadas).</returns>
    /// <remarks>Carregue em Game.LoadContent e reutilize em Draw. O caminho é relativo a Content e deve incluir a extensão.
    /// Um arquivo ausente ou PNG inválido gera erro de leitura. A primeira carga de cada caminho define o filtro até a textura ser descartada.</remarks>
    public Texture2D LoadTexture(string path, TextureFilter filter = TextureFilter.Linear)
    {
        if (_textures.TryGetValue(path, out var cached) && !cached.IsDisposed) return cached;
        using var stream = OpenContent(path);
        using var memory = new MemoryStream();
        stream.CopyTo(memory);
        DecodedImage image;
        try { image = PngDecoder.Decode(memory.ToArray()); }
        catch (Exception ex) when (ex is InvalidDataException or NotSupportedException)
        {
            throw new InvalidDataException($"Não foi possível carregar \"{path}\": {ex.Message}", ex);
        }
        var texture = Texture2D.FromPixels(_device, image.Width, image.Height, image.Rgba, filter);
        _textures[path] = texture;
        return texture;
    }

    /// <summary>Carrega e guarda em cache uma fonte TrueType do Content do jogo.</summary>
    /// <param name="path">Caminho TTF relativo à pasta Content, por exemplo Fonts/interface.ttf.</param>
    /// <param name="pixelHeight">Altura nominal entre 4 e 192 pixels.</param>
    /// <param name="characters">Conjunto de glifos pré-rasterizados; fallback '?' automático.</param>
    /// <param name="atlasSize">Tamanho do atlas quadrado entre 128 e 2048 pixels.</param>
    /// <returns>Fonte/atlas compartilhados até ContentManager.Dispose, sem reprocessamento em chamadas iguais.</returns>
    /// <remarks>O rasterizador é portátil e só roda no carregamento. Não requer fontes do sistema Android.
    /// Trate o resultado como emprestado: ao descarregar o conteúdo, o atlas é liberado.</remarks>
    public TrueTypeFont LoadTrueTypeFont(string path, float pixelHeight,
        string? characters = null, int atlasSize = 1024)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        characters ??= TrueTypeFont.DefaultCharacters;
        var key = (path, pixelHeight, characters, atlasSize);
        if (_trueTypeFonts.TryGetValue(key, out var cached) && !cached.IsDisposed) return cached;
        using var input = OpenContent(path);
        using var memory = new MemoryStream();
        input.CopyTo(memory);
        var loaded = TrueTypeFont.Bake(_device, memory.ToArray(), pixelHeight, characters, atlasSize);
        _trueTypeFonts[key] = loaded;
        return loaded;
    }

    /// <summary>Carrega um efeito sonoro (ex.: <c>"Audio/jump.wav"</c>). Cacheado.</summary>
    /// <param name="path">Caminho do arquivo dentro de `Content/`, por exemplo `Textures/hero.png`.</param>
    /// <returns>O som carregado.</returns>
    public SoundEffect LoadSound(string path)
    {
        if (_sounds.TryGetValue(path, out var cached) && !cached.IsDisposed) return cached;
        using var stream = OpenContent(path);
        using var memory = new MemoryStream();
        stream.CopyTo(memory);
        var sound = new SoundEffect(_audio, Audio, _audio.LoadSound(memory.ToArray(), path), path);
        _sounds[path] = sound;
        return sound;
    }

    /// <summary>Carrega uma música longa (ex.: <c>"Audio/theme.ogg"</c>) para tocar com <c>Audio.PlayMusic</c>. Cacheada.</summary>
    /// <param name="path">Caminho do arquivo dentro de `Content/`, por exemplo `Textures/hero.png`.</param>
    /// <returns>A música carregada.</returns>
    public Music LoadMusic(string path)
    {
        if (_music.TryGetValue(path, out var cached) && !cached.IsDisposed) return cached;
        using var stream = OpenContent(path);
        using var memory = new MemoryStream();
        stream.CopyTo(memory);
        var music = new Music(_audio, _audio.LoadMusic(memory.ToArray(), path), path);
        _music[path] = music;
        return music;
    }

    /// <summary>Lê um JSON e o converte para <typeparamref name="T"/> (campos públicos e propriedades; comentários e vírgula final são aceitos).</summary>
    /// <param name="path">Caminho do arquivo dentro de `Content/`, por exemplo `Textures/hero.png`.</param>
    /// <returns>O objeto lido do JSON.</returns>
    public T LoadJson<T>(string path)
    {
        var text = ReadText(path);
        try { return JsonSerializer.Deserialize<T>(text, JsonOptions) ?? throw new InvalidDataException($"\"{path}\" está vazio."); }
        catch (JsonException ex) { throw new InvalidDataException($"Não foi possível ler \"{path}\": {ex.Message}", ex); }
    }

    /// <summary>Carrega e guarda em cache um modelo estático glTF 2.0 ou GLB.</summary>
    /// <param name="path">Caminho relativo a Content. Referências externas ficam na pasta do modelo.</param>
    /// <returns>Modelo de propriedade do gerenciador de conteúdo.</returns>
    public StaticModel LoadStaticModel(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        if (_models.TryGetValue(path, out var existing) && !existing.IsDisposed) return existing;
        if (!_device.SupportsSpatialDrawing || StaticModelReader is not { } loader)
            throw new GraphicsFeatureException("O host não oferece carregamento glTF no backend atual.");
        string directory = path[..(path.LastIndexOf('/') + 1)];
        using var stream = OpenContent(path);
        try
        {
            var model = new StaticModel(_device, loader.Read(stream, relative => OpenContent(directory + relative)));
            _models[path] = model;
            return model;
        }
        catch (Exception ex) when (ex is InvalidDataException or NotSupportedException)
        {
            throw new InvalidDataException($"Não foi possível carregar \"{path}\": {ex.Message}", ex);
        }
    }

    /// <summary>Carrega layout declarativo de interface e seus recursos visuais.</summary>
    /// <param name="path">Definição .interface.json relativa a Content.</param>
    /// <returns>Interface que o jogo pode posicionar, desenhar e ligar a handlers em C#.</returns>
    public Lunet.UI.InterfaceLayout LoadInterface(string path) => new(Lunet.UI.InterfaceLayout.Parse(ReadText(path)), _device, this);

    /// <summary>Carrega um clip de sprites da folha e dos metadados publicados pelo Studio.</summary>
    /// <param name="path">Metadados .sprite-clips.json relativos a Content.</param>
    /// <param name="clip">Nome do clip. Nulo usa todos os quadros na ordem da folha.</param>
    /// <returns>Clip com a textura compartilhada e os tempos, pivôs e âncoras dos quadros.</returns>
    public SpriteAnimationClip LoadSpriteClip(string path, string? clip = null) => SpriteClipFile.Parse(ReadText(path)).Load(this, clip);

    /// <summary>Lê uma definição reutilizável de corpos, fixtures e juntas 2D.</summary>
    /// <param name="path">Definição .physics.json relativa a Content.</param>
    /// <returns>Recurso que o jogo pode instanciar em um PhysicsWorld de sua escolha.</returns>
    public PhysicsBlueprint LoadPhysicsBlueprint(string path) => new(PhysicsBlueprint.Read(ReadText(path)));

    /// <summary>Carrega os recursos e instâncias de uma composição espacial declarativa.</summary>
    /// <param name="path">Definição .composition.json relativa a Content.</param>
    /// <returns>Composição que pode ser desenhada no alvo e na ordem escolhidos pelo jogo. O chamador a libera.</returns>
    public SpatialComposition LoadSpatialComposition(string path) =>
        new SpatialComposition(CompositionDocument.Parse(ReadText(path)), _device, this);

    /// <summary>Lê um clip com trilhas de animação e eventos de Content.</summary>
    /// <param name="path">Definição .animation.json relativa a Content.</param>
    /// <returns>Clip validado, independente de backend, relógio ou objetos de jogo.</returns>
    public AnimationClip LoadAnimationClip(string path) => AnimationClip.Parse(ReadText(path));

    /// <summary>Carrega um material WGSL e seus parâmetros padrão. O chamador libera o material.</summary>
    /// <param name="path">Definição .material.json relativa a Content.</param>
    /// <returns>Material com pipeline e bindings prontos para uso.</returns>
    public GraphicsMaterial LoadGraphicsMaterial(string path) =>
        GraphicsMaterial.Create(_device, MaterialDefinition.Parse(ReadText(path)), ReadText, LoadTexture);

    /// <summary>Lê um mapa de tiles JSON v1 de Content/Data; o jogo pode carregar a textura por TexturePath.</summary>
    /// <param name="path">Caminho relativo do JSON dentro de Content.</param>
    /// <returns>Mapa imutável, independente de GPU e do Tile Studio.</returns>
    public TileMap LoadTileMap(string path)
    {
        try { return TileMap.Parse(ReadText(path)); }
        catch (InvalidDataException ex) { throw new InvalidDataException("Tilemap " + path + ": " + ex.Message, ex); }
    }

    /// <summary>Carrega um atlas de texturas (JSON com a textura e as regiões nomeadas). Cacheado.</summary>
    /// <param name="path">Caminho do arquivo dentro de `Content/`, por exemplo `Textures/hero.png`.</param>
    /// <param name="filter">Filtro de amostragem: `Point` (pixels nítidos) ou `Linear` (suave, padrão).</param>
    /// <returns>O atlas carregado.</returns>
    public TextureAtlas LoadAtlas(string path, TextureFilter filter = TextureFilter.Point)
    {
        if (_atlases.TryGetValue(path, out var cached) && !cached.Texture.IsDisposed) return cached;
        var (texturePath, regions) = TextureAtlas.Parse(ReadText(path));
        var atlas = new TextureAtlas(LoadTexture(texturePath, filter), regions);
        _atlases[path] = atlas;
        return atlas;
    }

    /// <summary>Lê as páginas de um atlas empacotado pelo Studio.</summary>
    /// <param name="path">Índice .atlas-set.json relativo a Content.</param>
    /// <param name="filter">Filtro de amostragem usado nas páginas.</param>
    /// <returns>Páginas na ordem do índice. Use os nomes das regiões em cada página.</returns>
    public IReadOnlyList<TextureAtlas> LoadAtlasPages(string path, TextureFilter filter = TextureFilter.Point)
    {
        using var index = JsonDocument.Parse(ReadText(path));
        if (index.RootElement.ValueKind != JsonValueKind.Object ||
            !index.RootElement.TryGetProperty("version", out var version) || version.ValueKind != JsonValueKind.Number ||
            !version.TryGetInt32(out int revision) || revision != 1 ||
            !index.RootElement.TryGetProperty("pages", out var pages) || pages.ValueKind != JsonValueKind.Array)
            throw new InvalidDataException("Índice de atlas sem páginas.");
        var result = new List<TextureAtlas>();
        var paths = new HashSet<string>(StringComparer.Ordinal);
        foreach (var entry in pages.EnumerateArray())
        {
            if (entry.ValueKind != JsonValueKind.String || entry.GetString() is not { Length: > 0 } page ||
                page.IndexOfAny(['\\', ':', '\0']) >= 0 || page.Split('/').Any(segment => segment is "" or "." or "..") ||
                !paths.Add(page))
                throw new InvalidDataException("Caminho de página inválido ou duplicado.");
            result.Add(LoadAtlas(page, filter));
        }
        if (result.Count == 0) throw new InvalidDataException("O atlas precisa de pelo menos uma página.");
        return result.AsReadOnly();
    }

    /// <summary>Carrega um efeito de partículas salvo pelo Particle Studio (<c>.particles.json</c>).</summary>
    /// <param name="path">Caminho do arquivo dentro de `Content/`, por exemplo `Effects/fogo.particles.json`.</param>
    /// <returns>A configuração do efeito.</returns>
    public ParticleSettings LoadParticles(string path) => ParticleJson.Read(ReadText(path));

    /// <summary>Cria um emissor pronto do efeito salvo pelo Particle Studio, com a taxa de emissão e o limite do arquivo.</summary>
    /// <param name="path">Caminho do arquivo dentro de `Content/`, por exemplo `Effects/fogo.particles.json`.</param>
    /// <param name="texture">Textura de cada partícula (por exemplo, <c>Texture2D.CreateCircle</c>).</param>
    /// <param name="seed">Semente do sorteio, para repetir o mesmo efeito.</param>
    /// <returns>Emissor; chame <c>Start()</c> para a emissão contínua ou <c>Burst</c>.</returns>
    public ParticleEmitter LoadParticleEmitter(string path, Texture2D texture, ulong seed = 1)
    {
        var (settings, rate, max) = ParticleJson.ReadWithEmission(ReadText(path));
        return new ParticleEmitter(texture, settings, max, seed) { EmissionRate = rate };
    }

    /// <summary>Libera uma textura carregada; a próxima <see cref="LoadTexture"/> a lê de novo (útil após editar o arquivo).</summary>
    /// <param name="path">Caminho do arquivo dentro de `Content/`, por exemplo `Textures/hero.png`.</param>
    public void UnloadTexture(string path)
    {
        if (_textures.Remove(path, out var texture)) texture.Dispose();
        foreach (var key in _atlases.Where(a => a.Value.Texture == texture).Select(a => a.Key).ToList()) _atlases.Remove(key);
    }

    /// <summary>Lê um arquivo de texto (UTF-8).</summary>
    /// <param name="path">Caminho relativo a Content.</param>
    /// <returns>O conteúdo do arquivo.</returns>
    public string ReadText(string path)
    {
        using var reader = new StreamReader(OpenContent(path));
        return reader.ReadToEnd();
    }

    /// <summary>Diz se o arquivo existe em Content.</summary>
    /// <param name="path">Caminho relativo a Content, com barras normais.</param>
    /// <returns>Verdadeiro se existe.</returns>
    public bool Exists(string path) => _source.Exists(path) ||
        (TryLegacyPath(path, out var relative) && _source.Exists(relative));

    // Legacy AI-generated code sometimes includes Content/ twice. Prefer the exact path when present.
    private Stream OpenContent(string path)
    {
        if (_source.Exists(path)) return _source.Open(path);
        if (TryLegacyPath(path, out var relative) && _source.Exists(relative))
            return _source.Open(relative);
        return _source.Open(path);
    }

    private static bool TryLegacyPath(string path, out string relative)
    {
        relative = "";
        if (string.IsNullOrWhiteSpace(path) || !path.StartsWith("Content/", StringComparison.Ordinal) ||
            path.Length <= "Content/".Length)
            return false;
        relative = path["Content/".Length..];
        return true;
    }

    /// <summary>Libera todas as texturas, sons e músicas carregadas.</summary>
    public void Dispose()
    {
        foreach (var model in _models.Values) model.Dispose();
        _models.Clear();
        foreach (var texture in _textures.Values) texture.Dispose();
        _textures.Clear();
        foreach (var font in _trueTypeFonts.Values) font.Dispose();
        _trueTypeFonts.Clear();
        _atlases.Clear();
        Audio.StopMusic();
        foreach (var music in _music.Values) music.Dispose();
        _music.Clear();
        foreach (var sound in _sounds.Values) sound.Dispose();
        _sounds.Clear();
    }
}
