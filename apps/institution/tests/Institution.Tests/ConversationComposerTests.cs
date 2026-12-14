using System.Text.Json.Nodes;
using Institution.Android;

namespace Institution.Tests;

public sealed class ConversationComposerTests
{
    [Fact]
    public void UnconfirmedSendKeepsSameKeyUntilAValidReceipt()
    {
        var draft = new ConversationComposer("cnv_estudo");
        var first = draft.Prepare("  Bons estudos  ");
        Assert.Same(first, draft.Prepare("Bons estudos"));
        Assert.False(draft.TryConfirm(first, null));
        Assert.False(draft.TryConfirm(first, Receipt("cnv_other", 1)));
        Assert.False(draft.TryConfirm(first, Receipt("cnv_estudo", 0)));
        Assert.Same(first, draft.Prepare("Bons estudos"));
        Assert.True(draft.TryConfirm(first, Receipt("cnv_estudo", 1)));
        Assert.NotEqual(first.RequestId, draft.Prepare("Bons estudos").RequestId);
    }

    [Fact]
    public void EditedDraftGetsANewKeyAndCannotBeClearedByOldResponse()
    {
        var draft = new ConversationComposer("cnv_estudo");
        var first = draft.Prepare("Versão 1");
        var revised = draft.Prepare("Versão 2");
        Assert.NotEqual(first.RequestId, revised.RequestId);
        Assert.False(draft.TryConfirm(first, Receipt("cnv_estudo", 1)));
        Assert.Same(revised, draft.Prepare("Versão 2"));
        Assert.True(draft.TryConfirm(revised, Receipt("cnv_estudo", 2)));
        Assert.Equal("cnv_estudo", revised.Arguments()["conversation_id"]!.ToString());
        Assert.Equal("Versão 2", revised.Arguments()["body"]!.ToString());
        Assert.Equal(revised.RequestId, revised.Arguments()["client_request_id"]!.ToString());
    }

    private static JsonObject Receipt(string id, long seq) => new()
    {
        ["id"] = "msg_fixture",
        ["conversation_id"] = id,
        ["seq"] = seq,
    };
}
