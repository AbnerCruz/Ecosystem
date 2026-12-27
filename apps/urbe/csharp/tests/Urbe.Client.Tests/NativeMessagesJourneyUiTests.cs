#if NUMA_IDENTITY_PILOT
using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Ecosystem.Identity.Client;
using Urbe.Client;

namespace Urbe.Client.Tests;

public sealed partial class HeadlessUiTests
{
    // Only tests/P32Numa/native.py starts the disposable server and supplies
    // the single test participant on stdin. No inbox or transport is injected.
    [Fact(Explicit = true)]
    public async Task P32_NativeMessagesFromNote() =>
        Assert.True(await Session.Dispatch<bool>(async () =>
        {
            using var input = JsonDocument.Parse(Console.OpenStandardInput());
            string Read(string key) => input.RootElement.GetProperty(key).GetString()!;
            var first = Read("phase") == "send";
            using var temp = new TempWorkspace();
            var notes = Directory.CreateDirectory(Path.Combine(temp.Root, "Notas")).FullName;
            var file = Path.Combine(notes, "Projeto.md");
            const string text = "Conferir a entrega\nTrecho local reservado";
            File.WriteAllText(file, text);
            var folder = new FolderVaultStorage(_ => Task.FromResult<string?>(notes), Path.Combine(temp.Root, "chosen.json"));
            Assert.NotNull(await folder.PickAsync());
            folder = new FolderVaultStorage(_ => throw new InvalidOperationException("unexpected picker"), Path.Combine(temp.Root, "chosen.json"));
            var issuer = new Uri("https://identity.invalid/realms/abi");
            using var http = new HttpClient(new FirstRunIssuer(issuer));
            var login = new MemoryRefreshTokenStore();
            login.Save("synthetic-refresh");
            var binding = new MessagesBinding(new Uri("https://127.0.0.1/"), issuer.AbsoluteUri,
                "numa-test", "messages-test", "subject-b", Read("instance"), "must-not-be-used");
            int resolved = 0, requested = 0;
            Task<string?> Access(CancellationToken token)
            {
                token.ThrowIfCancellationRequested();
                Interlocked.Increment(ref requested);
                return Task.FromResult<string?>(Read("participant"));
            }
            NumaMessagesGrant Grant(NumaAccount account, MessagesBinding profile) =>
                new(account, binding.Subject, profile, Access, (_, _) => throw new InvalidOperationException());
            var profile = NumaMessagesRegistration.FromAuthority(binding.Origin, binding.InstanceId,
                binding.Audience, issuer, binding.ClientId, (account, _) =>
                {
                    resolved++;
                    Assert.True(account.SignedIn);
                    return Task.FromResult<NumaMessagesCredential?>(new(binding.Subject, Access));
                });
            var device = new NumaDeviceLogin(http, issuer, binding.ClientId, "sync-test",
                new Uri("https://identity.invalid/numa/callback"), login,
                (_, _) => throw new InvalidOperationException("unexpected browser"), () => false, () => {}, messages: profile);
            var previous = MainView.DeviceLogin;
            MainView.DeviceLogin = device;
            var view = new MainView(folder);
            view.Customization.Device = new MemoryDeviceStore();
            var window = new Window { Width = 390, Height = 780, Content = view };
            window.Show();
            IEnumerable<T> Controls<T>() where T : Control => view.Dialogs.GetLogicalDescendants().OfType<T>();
            bool Has(string s) => Controls<TextBlock>().Any(b => b.Text == s);
            Button ButtonNamed(string name) => Controls<Button>().Single(b => b.Name == name);
            try
            {
                await view.InitializeAsync();
                await view.AccountStartup;
                Assert.True(device.HasSession);
                Assert.Null(view.Messages);
                Assert.Equal(0, resolved);
                foreach (var wrong in new[] { binding with { Audience = "sync-test" }, binding with { Audience = "elsewhere" },
                    binding with { Subject = "other" }, binding with { InstanceId = "other" },
                    binding with { Origin = new Uri("https://wrong.invalid") }, binding with { ClientId = "other" } })
                    Assert.False(await device.AttachMessagesAsync((account, _) =>
                        Task.FromResult<NumaMessagesGrant?>(Grant(account, wrong)), default));
                Assert.Equal(0, requested);
                view.OpenNoteByPath("Projeto.md");
                await Settle(window, view);
                Assert.Equal(text, view.Editor.Current?.Content);
                var excerpt = view.Editor.Current!.Content.Split('\n')[0];
                await view.Editor.BackAsync();
                view.ShowNotes();
                var menu = view.ShowNotesMenuAsync();
                await UiWait.UntilAsync(() => Has("Mensagens"), "menu");
                ClickButtonWithText(view.Dialogs, "Mensagens");
                await UiWait.UntilAsync(() => Has("Entrega"), "lista do participante");
                Assert.False(Has("Reservada"));
                ClickButtonWithText(view.Dialogs, "Entrega");
                await UiWait.UntilAsync(() => Controls<TextBox>().Any(t => t.Name == "MessageDraft" && t.IsEnabled), "histórico");
                Assert.Equal(1, resolved);
                var draft = Controls<TextBox>().Single(t => t.Name == "MessageDraft");
                Assert.True(string.IsNullOrEmpty(draft.Text));
                if (first)
                {
                    // The person explicitly supplies only the chosen line. A note is never a grant.
                    draft.Text = excerpt;
                    await UiWait.UntilAsync(() => ButtonNamed("MessageSend").IsEnabled, "envio");
                    ButtonNamed("MessageSend").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    await UiWait.UntilAsync(() => Has("Gravada no servidor"), "recibo");
                }
                else
                {
                    Assert.True(Has("Pessoa A · Entrega confirmada"));
                    ButtonNamed("MessageRefresh").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    await UiWait.UntilAsync(() => Has("Conversa atualizada"), "retomada");
                }
                Assert.Single(Controls<TextBlock>(), t => t.Text == "Pessoa B · " + excerpt);
                Assert.True(requested >= 4);
                Assert.Equal(text, File.ReadAllText(file));
                var inbox = view.Messages!;
                if (!first)
                {
                    File.WriteAllText(Path.Combine(Path.GetTempPath(), "revoke.request"), "");
                    await UiWait.UntilAsync(() => File.Exists(Path.Combine(Path.GetTempPath(), "revoke.done")), "retirada da concessão");
                    ButtonNamed("MessageRefresh").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                }
                else await device.SignOutAsync();
                await UiWait.UntilAsync(() => !view.Dialogs.IsOpen && inbox.Ended.IsCancellationRequested, "encerramento");
                await menu;
                Assert.Null(view.Messages);
                Assert.False(Has("Pessoa B · " + excerpt));
                return true;
            }
            finally
            {
                if (device.HasSession) await device.SignOutAsync();
                window.Close();
                MainView.DeviceLogin = previous;
            }
        }, TestContext.Current.CancellationToken));
}
#endif
