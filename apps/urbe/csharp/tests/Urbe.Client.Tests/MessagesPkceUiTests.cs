#if NUMA_IDENTITY_PILOT
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Ecosystem.Identity.Client;
using Urbe.Client;
using Urbe.Core;

namespace Urbe.Client.Tests;

public sealed partial class HeadlessUiTests
{
    private sealed class IssuerTraffic() : DelegatingHandler(new HttpClientHandler
        { AllowAutoRedirect = false, UseProxy = false, UseCookies = false })
    {
        public readonly List<string> Revoked = [];
        public readonly List<string> Exchanged = [];
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var destination = request.RequestUri!;
            Assert.Equal("https://127.0.0.1", destination.GetLeftPart(UriPartial.Authority));
            Assert.StartsWith("/realms/eco/", destination.AbsolutePath);
            var res = await base.SendAsync(request, ct);
            if (request.Method == HttpMethod.Post && res.IsSuccessStatusCode)
            {
                var form = System.Web.HttpUtility.ParseQueryString(await request.Content!.ReadAsStringAsync(ct));
                var client = form["client_id"]!;
                if (destination.AbsolutePath.EndsWith("/revoke")) { lock (Revoked) Revoked.Add(client); }
                else if (form["grant_type"] == "authorization_code")
                {
                    Assert.True(!string.IsNullOrWhiteSpace(form["code_verifier"]));
                    Exchanged.Add(client);
                }
            }
            return res;
        }
    }

    // The lab provides only a disposable login over stdin. Neither the participant nor a
    // bearer is passed to this test. Android's system browser is represented by a cookie jar.
    [Fact(Explicit = true)]
    public async Task P32_AccountBrowserMessages() =>
        Assert.True(await Session.Dispatch<bool>(async () =>
        {
            using var input = JsonDocument.Parse(Console.OpenStandardInput());
            string Read(string key) => input.RootElement.GetProperty(key).GetString()!;
            var phase = Read("phase");
            const string primary = "eco-numa", secondary = "eco-numa-mensagens";
            var issuer = new Uri("https://127.0.0.1/realms/eco");
            var callback = new Uri("https://127.0.0.1/numa/account/callback");
            using var browser = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseProxy = false });
            var traffic = new IssuerTraffic();
            using var http = new HttpClient(traffic);
            var login = new MemoryRefreshTokenStore();
            var resource = new MemoryRefreshTokenStore();
            int forms = 0;
            var corrupt = false;
            async Task<Uri> Browse(Uri url, CancellationToken ct)
            {
                Assert.True(url.GetLeftPart(UriPartial.Path) == issuer.AbsoluteUri + "/protocol/openid-connect/auth");
                var query = System.Web.HttpUtility.ParseQueryString(url.Query);
                Assert.Equal("S256", query["code_challenge_method"]);
                Assert.Equal("openid", query["scope"]);
                Assert.Equal(callback.AbsoluteUri, query["redirect_uri"]);
                var sync = query["client_id"] == primary;
                if (!sync)
                {
                    Assert.Equal(secondary, query["client_id"]);
                    Assert.Equal("none", query["prompt"]);
                }
                using var page = await browser.GetAsync(url, ct);
                if (!sync)
                {
                    Assert.Equal(HttpStatusCode.Found, page.StatusCode);
                    var redirect = page.Headers.Location!;
                    return corrupt ? new Uri(redirect.AbsoluteUri + "&state=foreign") : redirect;
                }

                forms++;
                var action = Regex.Match(await page.Content.ReadAsStringAsync(ct), "<form[^>]*action=\"([^\"]+)\"");
                Assert.True(action.Success);
                var post = new Uri(WebUtility.HtmlDecode(action.Groups[1].Value));
                Assert.StartsWith(issuer.AbsoluteUri + "/login-actions/", post.AbsoluteUri, StringComparison.Ordinal);
                using var response = await browser.PostAsync(post, new FormUrlEncodedContent(
                    new Dictionary<string,string> { ["username"] = Read("user"), ["password"] = Read("password") }), ct);
                Assert.Equal(HttpStatusCode.Found, response.StatusCode);
                return response.Headers.Location!;
            }
            var delivery = input.RootElement.TryGetProperty("agent", out _);
            var copies = new List<NoteCopyRequest>();
            string? destination = null;
            ValueTask<bool> Permit(NoteCopyRequest r, CancellationToken ct)
            {
                ct.ThrowIfCancellationRequested();
                copies.Add(r);
                return ValueTask.FromResult(r.Recipient.InstanceId == Read("instance") &&
                    r.Recipient.PrincipalId == Read("principal") && r.AgentId == Read("agent") &&
                    r.OrganizationId == Read("org") && r.ConversationId == Read("chat") &&
                    r.DestinationVault == destination && r.Classification == "org");
            }
            NumaDeviceLogin NewDevice() => new(http, issuer, primary, "lab-sync", callback, login, Browse,
                () => false, () => { }, messagesProfile: new(Read("instance"), resource)
                { MayCopyToNotes = delivery ? Permit : null });
            var device = NewDevice();
            using var temp = new TempWorkspace();
            var notes = Directory.CreateDirectory(Path.Combine(temp.Root, "Notas")).FullName;
            var file = Path.Combine(notes, "Projeto.md");
            const string text = "Conferir a entrega\nTrecho privado";
            File.WriteAllText(file, text);
            var folder = new FolderVaultStorage(_ => Task.FromResult<string?>(notes), Path.Combine(temp.Root, "chosen.json"));
            Assert.NotNull(await folder.PickAsync());
            folder = new FolderVaultStorage(_ => throw new InvalidOperationException("Unexpected picker"), Path.Combine(temp.Root, "chosen.json"));
            var previous = MainView.DeviceLogin;
            MainView.DeviceLogin = device;
            var view = new MainView(folder);
            view.Customization.Device = new MemoryDeviceStore();
            var window = new Window { Width = 390, Height = 780, Content = view };
            window.Show();
            IEnumerable<T> Controls<T>() where T : Control => view.Dialogs.GetLogicalDescendants().OfType<T>();
            bool Has(string s) => Controls<TextBlock>().Any(b => b.Text == s);
            Button ButtonNamed(string name) => Controls<Button>().Single(t => t.Name == name);
            async Task Select(string action)
            {
                var menu = action == "Mensagens" ? view.ShowWorkspaceToolsAsync() : view.ShowWorkspaceAccountAsync();
                await UiWait.UntilAsync(() => Has(action), action);
                ClickButtonWithText(view.Dialogs, action);
                await menu;
            }
            try
            {
                await view.InitializeAsync();
                await view.AccountStartup;
                view.OpenNoteByPath("Projeto.md");
                await Settle(window, view);
                Assert.Equal(text, view.Editor.Current?.Content);
                var excerpt = view.Editor.Current!.Content.Split('\n')[0];
                await view.Editor.BackAsync();
                await Select("Conectar à Conta Abi");
                await view.AccountStartup;
                Assert.True(device.HasSession);
                Assert.Null(resource.Load());
                Assert.Equal([primary], traffic.Exchanged);
                if (phase == "send")
                {
                    corrupt = true;
                    await Assert.ThrowsAsync<SessionException>(() =>
                        device.OpenRegisteredMessagesAsync(device.AuthenticatedAccount!, TestContext.Current.CancellationToken));
                    Assert.Equal([primary], traffic.Exchanged);
                    Assert.Null(resource.Load());
                    corrupt = false;
                }
                if (delivery) destination = ReaderSessionCatalog.VaultKey(Path.GetFullPath(notes));
                var open = Select("Mensagens");
                await UiWait.UntilAsync(() => Has("Entrega") || Has("O acesso a Mensagens ainda não está disponível para esta conta."), "conversas");
                Assert.True(Has("Entrega"));
                ClickButtonWithText(view.Dialogs, "Entrega");
                await UiWait.UntilAsync(() => Controls<TextBox>().Any(t => t.Name == "MessageDraft" && t.IsEnabled), "histórico");
                Assert.Equal(1, forms);
                Assert.Equal([primary, secondary], traffic.Exchanged);
                Assert.True(login.Load() != null && resource.Load() != null && login.Load() != resource.Load());
                if (delivery)
                {
                    void Tap(string name) => ButtonNamed(name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    if (phase == "lost")
                    {
                        var draft = Controls<TextBox>().Single(t => t.Name == "MessageDraft");
                        draft.Text = excerpt;
                        for (var attempt = 0; attempt < 2; attempt++)
                        {
                            await UiWait.UntilAsync(() => ButtonNamed("MessageSend").IsEnabled, "enviar");
                            Tap("MessageSend");
                            await UiWait.UntilAsync(() => ButtonNamed("MessageSend").IsEnabled &&
                                Has("Sem confirmação. Tente enviar novamente."), "resposta perdida");
                            Assert.Equal(excerpt, draft.Text);
                        }
                        Tap("MessageClose");
                    }
                    else
                    {
                        Assert.Single(Controls<TextBlock>(), t => t.Text == "Lab · " + excerpt);
                        Assert.Single(Controls<TextBlock>(), t => t.Text == "Mai (agente) · Segue a entrega");
                        Tap("MessageWork");
                        await UiWait.UntilAsync(() => Has("Execução concluída · Mai") &&
                            ButtonNamed("MessageWork").IsEnabled, "andamento");
                        Tap("MessageReviewNote");
                        await UiWait.UntilAsync(() => Has("Resultado editável"), "prévia");
                        Assert.Single(copies);
                        if (phase == "revoke")
                        {
                            File.WriteAllText(Path.Combine(Path.GetTempPath(), "preview"), "ready");
                            await UiWait.UntilAsync(() => File.Exists(Path.Combine(Path.GetTempPath(), "revoked")), "revogação");
                        }
                        Tap(phase == "reject" ? "MessageNoteReject" : "MessageNoteCreate");
                    }
                    await open;
                    await view.Dialogs.MessagesTransition;
                    Assert.Equal(text, File.ReadAllText(file));
                    if (phase == "accept")
                    {
                        Assert.Equal(2, copies.Count);
                        Assert.Equal(copies[0], copies[1]);
                        var r = copies[0];
                        var path = Assert.Single(Directory.GetFiles(notes, "Nota da Mai*.md"));
                        Assert.Equal(r.DestinationName, Path.GetFileName(path));
                        await UiWait.UntilAsync(() => view.Editor.Current?.Path == r.DestinationName, "abrir entrega");
                        var created = File.ReadAllText(path);
                        Assert.Contains("Resultado editável", created);
                        foreach (var part in new[] { "Recibo da Mai", r.AgentId, r.ExecutionId, r.ArtifactId, r.Sha256,
                            r.RequestId, r.MessageId, r.ConversationId }) Assert.Contains(part, created);
                        view.Editor.SetMode(EditorMode.Fonte);
                        view.Editor.Editor.Text = created + "\nEdição local";
                        await view.Editor.BackAsync();
                        Assert.Contains("Edição local", File.ReadAllText(path));
                        Assert.Single(Directory.GetFiles(notes, "Nota da Mai*.md"));
                    }
                    else
                    {
                        Assert.Empty(Directory.GetFiles(notes, "Nota da Mai*.md"));
                        Assert.Equal(phase == "lost" ? 0 : 1, copies.Count);
                    }
                    return true;
                }
                if (phase != "send") Assert.Single(Controls<TextBlock>(), t => t.Text == "Lab · " + excerpt);
                if (phase != "read")
                {
                    var draft = Controls<TextBox>().Single(t => t.Name == "MessageDraft");
                    Assert.True(string.IsNullOrEmpty(draft.Text));
                    draft.Text = phase == "send" ? excerpt : "Entrega confirmada";
                    Assert.False(string.IsNullOrWhiteSpace(draft.Text));
                    await UiWait.UntilAsync(() => ButtonNamed("MessageSend").IsEnabled, "envio");
                    ButtonNamed("MessageSend").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    await UiWait.UntilAsync(() => Has("Gravada no servidor"), "recibo");
                }
                if (phase != "send") Assert.Single(Controls<TextBlock>(), t => t.Text == "Peer · Entrega confirmada");
                Assert.False(Has("Trecho privado"));
                Assert.Equal(text, File.ReadAllText(file));
                var inbox = view.Messages!;
                ButtonNamed("MessageClose").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await open;
                await view.Dialogs.MessagesTransition;
                if (phase == "read")
                {
                    // Device process ends with both stores intact. The next
                    // login owner can sign out before any network restoration.
                    device.AuthenticatedAccount!.Dispose();
                    var restarted = NewDevice();
                    Assert.True(restarted.MayHaveStoredSession);
                    Assert.False(restarted.HasSession);
                    await restarted.SignOutAsync();
                }
                else await Select("Sair da Conta Abi neste aparelho");
                await UiWait.UntilAsync(() => !device.HasSession && inbox.Ended.IsCancellationRequested, "saída");
                Assert.Null(view.Messages);
                Assert.Null(login.Load());
                Assert.Null(resource.Load());
                Assert.Equal([primary,secondary], traffic.Revoked.Order().ToArray());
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
