using Hub.Core;
namespace Hub.Tests;

public class LibraryHomeTests
{
    [Fact]
    public void FirstLoadDoesNotAnnounceFailureOrSuccess()
    {
        Assert.Null(HubScreenBuilder.BuildLibrary(null, loading: true).Banner);
        Assert.NotNull(HubScreenBuilder.BuildLibrary(null).Banner);
        Assert.DoesNotContain("Atualizado", HubScreenBuilder.LibraryStatus(null, DateTime.Today));
    }

    [Fact]
    public void EmptyResponseIsNotARefreshSuccess()
    {
        var empty = new HubSnapshot([], new PastNowNext([], [], []),
            new Dictionary<string, Datum<IReadOnlyList<ReleaseInfo>>>(), false);
        Assert.DoesNotContain("Atualizado", HubScreenBuilder.LibraryStatus(empty, DateTime.Today));
        Assert.Empty(HubScreenBuilder.BuildLibrary(empty).Sections);
    }
}
