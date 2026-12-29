using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;

namespace Mai.Client;

public static class MaiProfile
{
    public const string Host = "conta.abicruz.com.br";
    public const string Issuer = "https://" + Host + "/realms/eco";
    public const string Callback = "https://" + Host + "/mai/account/callback";
    public const string Client = "eco-mai-mensagens";
    public const string Audience = "abi-mensagens-mai-v1";
}

public sealed class MaiApp : Application
{
    public static Func<MainView>? CreateView { get; set; }
    public static MainView? ActiveView { get; private set; }

    public override void Initialize()
    {
        RequestedThemeVariant = ThemeVariant.Light;
        Styles.Add(new FluentTheme());
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is ISingleViewApplicationLifetime single && CreateView != null)
            single.MainView = ActiveView = CreateView();
        base.OnFrameworkInitializationCompleted();
    }
}
