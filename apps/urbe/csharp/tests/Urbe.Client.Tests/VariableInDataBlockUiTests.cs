using Avalonia.Threading;
using Urbe.Client;

namespace Urbe.Client.Tests;

/// <summary>P21 (#1113): a declared variable (@Limite = 10) works inside the steps of a ```dados block and follows its changes. Headless; not DEVICE.</summary>
public sealed partial class HeadlessUiTests
{
    [Fact]
    public async Task VariableInDataStep_FiltersByItsValue_AndFollowsAChange() =>
        Assert.True(await Session.Dispatch<bool>(async () =>
        {
            var dir = Path.Combine(Path.GetTempPath(), "urbe-p21-" + Guid.NewGuid().ToString("N"));
            var vault = Path.Combine(dir, "vault");
            Directory.CreateDirectory(vault);
            const string decl = "# Regras\n\n@Limite = 10 ^sym-aaaa1111\n";
            const string note = "# Gastos\n\n```dados\nfonte: gastos.csv\nfiltrar valor > @Limite\n```\n";
            File.WriteAllText(Path.Combine(vault, "Regras.md"), decl);
            File.WriteAllText(Path.Combine(vault, "Gastos.md"), note);
            File.WriteAllText(Path.Combine(vault, "gastos.csv"), "item,valor\nPequeno,5\nMedio,50\nGrande,500\n");
            var previous = UrbeApp.LocalStatePath;
            UrbeApp.LocalStatePath = Path.Combine(dir, "app", "notes-state.json");
            try
            {
                var (view, window) = await OpenSemanticVaultAsync(dir, vault);
                view.OpenNoteByPath("Gastos.md");
                view.Editor.ReadOnly = true;
                Dispatcher.UIThread.RunJobs();
                await UiWait.UntilAsync(() => ReadingText(view).Contains("Medio") && ReadingText(view).Contains("Grande") && !ReadingText(view).Contains("Pequeno"), "o filtro usa @Limite = 10", 5000, () => Dispatcher.UIThread.RunJobs());

                await view.Mutations.ApplyAsync(new Urbe.Core.Mutation.NoteMutation("Regras.md", decl.Replace("= 10", "= 100"), Urbe.Core.Mutation.MutationActor.Person));
                await UntilNotesSaved(view);
                await UiWait.UntilAsync(() => ReadingText(view).Contains("Grande") && !ReadingText(view).Contains("Medio"), "o bloco acompanha @Limite = 100", 5000, () => Dispatcher.UIThread.RunJobs());

                Assert.Equal(note, File.ReadAllText(Path.Combine(vault, "Gastos.md")));   // the note keeps the variable, never its value
                window.Close();
                return true;
            }
            finally
            {
                UrbeApp.LocalStatePath = previous;
                try { Directory.Delete(dir, true); } catch (IOException) { }
            }
        }, CancellationToken.None));
}
