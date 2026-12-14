using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Urbe.Client;

namespace Urbe.Client.Tests;

public sealed class ActivitySafeAreaTests
{
    [Fact]
    public async Task AndroidRootAvoidsSystemBarsAndReflowsWhenInsetsChange() => Assert.True(await HeadlessUiTests.Session.Dispatch<bool>(() =>
    {
        var view = new Grid();
        var root = UrbeApp.CreateActivityRoot(view);
        var viewport = new Size(400, 800);

        void CheckArea(Thickness insets, Rect expected)
        {
            // Match Avalonia TopLevel's style-priority application of platform insets to the content root.
            using var applied = root.SetValue(Decorator.PaddingProperty, insets, BindingPriority.Style);
            root.Measure(viewport);
            root.Arrange(new Rect(viewport));
            Assert.Equal(expected, view.Bounds);
        }

        CheckArea(new Thickness(0, 28, 0, 24), new Rect(0, 28, 400, 748));
        CheckArea(new Thickness(18, 0, 12, 0), new Rect(18, 0, 370, 800));
        CheckArea(new Thickness(0), new Rect(0, 0, 400, 800));
        return Task.FromResult(true);
    }, CancellationToken.None));
}
