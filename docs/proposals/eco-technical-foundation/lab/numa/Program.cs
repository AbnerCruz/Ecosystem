using System.Security.Cryptography;
using System.Text;
using Urbe.Client;
using Urbe.Core;

const string SeedPath = "fontes/limites.md";
const string DraftPath = "estudos/aula.md";
const string Seed = "# Limites\n\nA taxa média usa dois pontos.\n";
var seedHex = HashText(Seed);
var draft = "# Aula sintética\n\nAutor informado: Ada-fixture\n\n" +
            $"Fonte: [[{SeedPath}]]\nSHA-256 da fonte informada: {seedHex}\n";
var edited = draft + "\nExemplo: f(x)=x².\n";
if (args.Length != 2) throw new ArgumentException("create|edit|verify and fresh disposable fixture path");
var root = Path.GetFullPath(args[1]);
var vault = Path.Combine(root, "vault");
var selection = Path.Combine(root, "selection.json");
var storage = new FolderVaultStorage(_ => Task.FromResult<string?>(vault), selection);

switch (args[0])
{
    case "create":
        Directory.CreateDirectory(vault);
        Require(!File.Exists(selection), "fixture already used");
        Require((await storage.PickAsync())?.Documents.Count == 0, "new empty vault");
        await storage.CreateTextFileAsync(SeedPath, Seed);
        await storage.CreateTextFileAsync(DraftPath, draft);
        await Verify(DraftPath, draft);
        await Verify(SeedPath, Seed);
        try
        {
            await storage.CreateTextFileAsync(DraftPath, "undesired overwrite");
            throw new InvalidOperationException("duplicate creation accepted");
        }
        catch (IOException e) when (e.Message.Contains("Já existe", StringComparison.Ordinal))
        {
            await Verify(DraftPath, draft);
        }
        Console.WriteLine($"create: draft={HashText(draft)}; duplicate refused; source={seedHex}");
        break;
    case "edit":
        await ReopenExpect(draft);
        var baseDigest = Convert.FromHexString(HashText(draft));
        await storage.SaveExistingTextFileIfUnchangedAsync(DraftPath, edited, baseDigest);
        try
        {
            await storage.SaveExistingTextFileIfUnchangedAsync(DraftPath, "stale overwrite", baseDigest);
            throw new InvalidOperationException("stale edit accepted");
        }
        catch (IOException e) when (e.Message.Contains("Conflito", StringComparison.Ordinal))
        {
            await Verify(DraftPath, edited);
        }
        Console.WriteLine($"edit: draft={HashText(edited)}; stale hash refused; source unchanged");
        break;
    case "verify":
        await ReopenExpect(edited);
        Require(await storage.ReaderRevisionAsync(DraftPath) != HashText(draft), "wrong revision");
        Console.WriteLine("reopen: editable Markdown bytes, declared author and source still present; verified source hash");
        break;
    default:
        throw new ArgumentException("unknown phase");
}

async Task ReopenExpect(string text)
{
    var opened = await storage.RestoreAsync() ?? throw new InvalidOperationException("vault did not reopen");
    var document = opened.Documents.Single(x => x.Path == DraftPath);
    Require(document.Text == text && !opened.IsReadOnly, "expected editable document");
    await Verify(DraftPath, text);
    await Verify(SeedPath, Seed);
}

async Task Verify(string relative, string expected)
{
    var revision = await storage.ReaderRevisionAsync(relative);
    var bytes = await File.ReadAllBytesAsync(Path.Combine(vault, relative));
    Require(bytes.AsSpan().SequenceEqual(Encoding.UTF8.GetBytes(expected)), "bytes differ");
    Require(revision == HashText(expected), "reader revision differs from byte SHA-256");
}

static string HashText(string text) =>
    Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text))).ToLowerInvariant();
static void Require(bool condition, string reason)
{
    if (!condition) throw new InvalidOperationException(reason);
}
