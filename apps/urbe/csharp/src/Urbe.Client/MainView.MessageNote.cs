using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Urbe.Client.Ui;
using Urbe.Core;
using Urbe.Core.Mutation;

namespace Urbe.Client;

internal sealed record NoteSelection(MessagesInbox.Delivery Delivery, IReadOnlySet<string> OwnRequests);

public sealed partial class MainView
{
    // Close the conversation before opening another sheet. Bind to that exact local folder
    // and login throughout preview, explicit consent and creation. No cross-domain sync grant.
    private Func<NoteSelection, Action<Task>, Task>? CaptureNoteDestination(MessagesInbox inbox, CancellationToken ct)
    {
        if (!inbox.OffersNotes || !VaultWritable || _vault is not ISessionNoteStorage storage ||
            storage.AtlasVaultSessionKey is not { Length: > 0 } key || _library is not { } library ||
            _store is not { } store) return null;
        bool LocalVault()
        {
#if NUMA_IDENTITY_PILOT
            if (_workspace != null) return false;
#endif
            return ReferenceEquals(_vault, storage) && storage.AtlasVaultSessionKey == key;
        }
        if (!LocalVault()) return null;
        var destination = ReaderSessionCatalog.VaultKey(key);
        bool SameTarget() => !ct.IsCancellationRequested && ReferenceEquals(Messages, inbox) && VaultWritable &&
            LocalVault() && ReferenceEquals(library, _library) && ReferenceEquals(store, _store);

        return async (selection, active) =>
        {
            try
            {
                if (!SameTarget() || Dialogs.IsOpen) return;
                var preview = await inbox.ReviewAsync(selection.Delivery, selection.OwnRequests, destination, ct);
                if (!SameTarget() || Dialogs.IsOpen) return;
                var r = preview.Receipt;
                var path = r.DestinationName;
                if (store.Get(path) != null || _contents.ContainsKey(path))
                {
                    ShowLifeNotice("A nota de destino já existe. Nenhum arquivo foi substituído.", ToastKind.Warning);
                    return;
                }
                var confirm = Dialogs.ReviewMessageNoteAsync(preview, storage.VaultName ?? "Cofre aberto");
                active(confirm);
                if (!await confirm) return;
                await Dialogs.MessagesTransition.WaitAsync(ct);
                if (!SameTarget() || Dialogs.IsOpen) return;
                var current = await inbox.ReviewAsync(selection.Delivery, selection.OwnRequests, destination, ct);
                if (current != preview || !SameTarget() || Dialogs.IsOpen) throw new InvalidDataException();

                // Literal text only. The app supplies the seal; the service does not attest a model name.
                var text = AiAuthorship.Attribute(null, $"```text\n{preview.Text}\n```", string.Empty) +
                    $"\n\n---\n\nRecibo da Mai · {r.Recipient.InstanceId} · {r.Classification} · {r.OrganizationId}\n\n" +
                    $"Agente {r.AgentId} · execução {r.ExecutionId}\n\n" +
                    $"Conversa {r.ConversationId} · pedido {r.RequestId} · mensagem {r.MessageId} ({r.Sequence})\n\n" +
                    $"Artefato {r.ArtifactId} · versão {r.Version} · SHA-256 {r.Sha256}\n";

                // This consent is for a new note. Do not forward to plugin save handlers or enqueue a Sync effect.
                var writer = new NoteMutationService(new MutationHost(this, async (name, value) =>
                {
                    if (!SameTarget() || name != path || store.Get(name) != null) throw new InvalidOperationException();
                    await storage.CreateInSessionAsync(key, name, value, ct);
                    if (!SameTarget()) throw new InvalidOperationException();
                }));
                await writer.ApplyAsync(new NoteMutation(path, text, MutationActor.Assistant(r.AgentId),
                    MutationMode.Create, SealsManagedByEngine: true));
                if (!SameTarget()) return;
                AfterAssistantWrite(path);
                // Notes can be a sheet over an open document. Never replace that editor or flush its draft.
                if (Editor.IsVisible) ShowLifeNotice($"A nota “{path}” foi criada no cofre.", ToastKind.Success);
                else OpenNoteByPath(path);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
            catch (Exception ex) when (ex is InvalidOperationException or HttpRequestException or IOException or
                UnauthorizedAccessException or InvalidDataException or JsonException or OperationCanceledException)
            {
                if (!ct.IsCancellationRequested)
                    ShowLifeNotice("Não foi possível confirmar a entrega. Confira o acesso, a versão e o cofre.", ToastKind.Warning);
            }
        };
    }
}

public sealed partial class UrbeDialogs
{
    internal Task<bool> ReviewMessageNoteAsync(MessagesInbox.Preview note, string vault) => Open<bool>(finish =>
    {
        var r = note.Receipt;
        var reject = Action("Recusar", false);
        reject.Name = "MessageNoteReject";
        reject.Click += (_, _) => finish(false);
        var create = Action("Criar nota", true);
        create.Name = "MessageNoteCreate";
        create.Click += (_, _) => finish(true);
        var buttons = new Grid { ColumnDefinitions = new("*,*"), ColumnSpacing = 8, Children = { reject, create } };
        Grid.SetColumn(create, 1);
        var body = new StackPanel { Spacing = 10, Children =
        {
            Head("Revisar entrega", $"Criar uma cópia editável em {vault}?\n{r.DestinationName}\n" +
                $"Agente {r.AgentId} · versão {r.Version} · {r.Size} bytes", () => finish(false)),
            new ScrollViewer { MaxHeight = 190, Content = new TextBlock { Text = note.Text,
                Name = "MessageNotePreview", TextWrapping = Avalonia.Media.TextWrapping.Wrap, Foreground = UrbeTheme.Brush(UrbeTheme.Text) } },
            new TextBlock { Text = "A nota incluirá o recibo de origem. Nenhum arquivo existente será substituído.",
                TextWrapping = Avalonia.Media.TextWrapping.Wrap, Foreground = UrbeTheme.Brush(UrbeTheme.Text2) },
            buttons
        } };
        return (body, false, null, reject);
    });
}
