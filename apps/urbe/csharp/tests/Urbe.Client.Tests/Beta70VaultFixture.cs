using System.Security.Cryptography;
using System.Text;
using Urbe.Core;

namespace Urbe.Client.Tests;

/// <summary>
/// The synthetic beta 70 (1.8.4) vault of NUM-R11, built on a real folder for the UI tests. It is a copy of the generator in
/// Urbe.Core.Tests/Beta70VaultCompatibilityTests (a different assembly; the Core one stays the authority of the content).
/// No personal data. Automated evidence only, never a device validation.
/// </summary>
internal static class Beta70VaultFixture
{
    public const string IdAlfa = "doc_00000001-0000-4000-8000-000000000000";
    public const string IdBeta = "doc_00000002-0000-4000-8000-000000000000";
    public const string IdGama = "doc_00000003-0000-4000-8000-000000000000";
    public const string AlfaText = "# Alfa\nlink para [[Beta]]\n";

    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 0x0D, 0x49, 0x48, 0x44, 0x52, 0xFF, 0xFE, 0x00, 0x0A, 0x0D, 0x0A];
    private static readonly byte[] Pdf = Encoding.ASCII.GetBytes("%PDF-1.4\r\n%âã\r\n1 0 obj<<>>endobj\r\n").Concat(new byte[] { 0xE2, 0xE3, 0xCF, 0xD3, 0, 1 }).ToArray();
    private static readonly byte[] Latin1Note = Encoding.Latin1.GetBytes("# Antiga\r\nacentuação: ção\r\n");
    private static readonly byte[] BomNote = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes("# Com BOM\r\nolá\r\n")).ToArray();

    public const string Mapa = """
    {
     "v": 4, "app": "Urbe", "version": "1.8.4-beta", "mundo": "placas-1", "salvo": "2026-10-01T10:00:00.000Z",
     "camera": {"x":120,"y":90,"z":1},
     "regioes": [
      {"caminho":"Pasta","nome":"Pasta","cor":"#4aa3ff","x":30,"y":30,"w":12,"h":10,"cells":null,"descricao":""},
      {"caminho":"Vazia","nome":"Vazia","cor":"#ffaa00","x":50,"y":30,"w":8,"h":8,"cells":null,"descricao":""}
     ],
     "notas": {
      "Alfa.md": {"id":"doc_00000001-0000-4000-8000-000000000000","x":32,"y":32,"sprite":"house1","tags":[],"anexos":[],"criado":"2026-09-01","modificado":"2026-09-02","aiLocal":null},
      "Beta.md": {"id":"doc_00000002-0000-4000-8000-000000000000","x":36,"y":33,"sprite":"house2","tags":["a"],"anexos":["Pasta/logo.png"],"criado":"2026-09-03","modificado":"2026-09-04","aiLocal":null},
      "Pasta/Gama.md": {"id":"doc_00000003-0000-4000-8000-000000000000","x":34,"y":36,"sprite":"house1","tags":[],"anexos":[],"criado":"2026-09-05","modificado":"2026-09-06","aiLocal":null}
     },
     "construcoes": [
      {"id":"ast_1","nome":"logo.png","caminho":"Pasta","parentNoteName":"Beta","parentId":"doc_00000002-0000-4000-8000-000000000000","x":40,"y":40,"files":[{"nome":"logo.png","tipo":"image","mime":"image/png","relPath":"Pasta/logo.png","folderPath":"Pasta","tamanho":22,"cacheId":"asset_1"}]}
     ]
    }
    """;

    public const string Mundo = "{\n \"v\": 1,\n \"semente\": 424242,\n \"placas\": [[0,1],[1,0]]\n}\n";

    private const string Trash =
        """{"version":1,"items":[{"document":{"id":"doc_00000009-0000-4000-8000-000000000000","path":"Velha.md","title":"Velha","content":"# Velha\n","properties":{},"tags":[],"links":[],"created":"2026-08-01","modified":"2026-08-02","revision":1},"deletedAt":1790000000000,"originalPath":"Velha.md"}]}""";
    private const string History =
        """{"version":1,"documents":{"doc_00000001-0000-4000-8000-000000000000":[{"timestamp":1790000000000,"path":"Alfa.md","content":"# Alfa antigo\n"}]}}""";
    private const string Compositions =
        """{"version":1,"items":[{"id":"cmp_1","name":"Livro","type":"book","sources":["doc_00000001-0000-4000-8000-000000000000","doc_00000002-0000-4000-8000-000000000000"],"order":["doc_00000002-0000-4000-8000-000000000000","doc_00000001-0000-4000-8000-000000000000"],"created":"2026-09-01","modified":"2026-09-02"}]}""";

    public static void Build(string dir)
    {
        void W(string rel, byte[] bytes)
        {
            var full = Path.Combine(dir, rel);
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            File.WriteAllBytes(full, bytes);
        }
        W("Alfa.md", Encoding.UTF8.GetBytes(AlfaText));
        W("Beta.md", Encoding.UTF8.GetBytes("# Beta\r\ncrlf preservado\r\n![[logo.png]]\r\n"));
        W("Pasta/Gama.md", Encoding.UTF8.GetBytes("# Gama\nSem final de linha"));
        W("Antiga.md", Latin1Note);
        W("ComBom.md", BomNote);
        W("Sem registro no mapa.md", Encoding.UTF8.GetBytes("# Sem id\n"));
        W("Pasta/logo.png", Png);
        W("Anexos/manual.pdf", Pdf);
        W("Anexos/dados.bin", Enumerable.Range(0, 300).Select(i => (byte)(i * 7)).ToArray());
        Directory.CreateDirectory(Path.Combine(dir, "Vazia"));
        W(".urbe/mapa.json", Encoding.UTF8.GetBytes(Mapa));
        W(".urbe/mundo.json", Encoding.UTF8.GetBytes(Mundo));
        W(".urbe/trash.json", Encoding.UTF8.GetBytes(Trash));
        W(".urbe/history.json", Encoding.UTF8.GetBytes(History));
        W(".urbe/compositions.json", Encoding.UTF8.GetBytes(Compositions));
        W(".urbe/tutorial.json", Encoding.UTF8.GetBytes("""{"versao":3,"em":"2026-09-01"}"""));
        W(".urbe/merged-v1.json", Encoding.UTF8.GetBytes("""{"Cidade antiga":{"folder":"Cidades/Cidade antiga","importedAt":"2026-08-30"}}"""));
        W(".urbe/origens/Cidade antiga.json", Encoding.UTF8.GetBytes("""{"v":2,"notas":{}}"""));
        W(".urbe/identity.json", Encoding.UTF8.GetBytes(
            "{\"version\":1,\"docs\":{\"" + IdAlfa + "\":{\"path\":\"Alfa.md\",\"fingerprint\":\"" + VaultIdentity.Fingerprint(AlfaText) + "\",\"seen\":\"2026-09-02\"}}}"));
    }

    /// <summary>Hash of every file of the folder, by relative path.</summary>
    public static Dictionary<string, string> HashAll(string dir) =>
        Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories).ToDictionary(
            f => Path.GetRelativePath(dir, f).Replace('\\', '/'),
            f => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(f))), StringComparer.Ordinal);
}
