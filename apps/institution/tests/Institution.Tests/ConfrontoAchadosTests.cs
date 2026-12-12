using System.Text.Json.Nodes;
using Institution.Core.Application;

namespace Institution.Tests;

/// <summary>
/// Laboratory tests for the code findings of the #1109 confrontation (docs/proposals/eco-1109-reconciliacao/CONFRONTO-CODIGO-MAI.md).
/// They pin what the code does TODAY, so each finding stops being a hypothesis. They are not a specification:
/// a passing test here describes a gap, and whoever fixes the gap inverts the assertion in the same change.
/// Simulated model only (ScriptedModel), never evidence of real AI behaviour.
/// </summary>
public sealed class ConfrontoAchadosTests
{
    [Fact] // finding 1: a principal with no grant over an organization wakes that organization's agent through a conversation
    public async Task Achado1_HumanWithoutAnyGrant_WakesAnotherOrganizationsAgent_ByConversation()
    {
        using var t = new Inst();
        var x = t.Org("X");
        var ax = t.Agent("AX", x);
        var h = t.Do("principals.create_human", new() { ["name"] = "Sem grant" })!["id"]!.ToString();
        var asH = t.As(h);
        Assert.Empty((JsonArray)t.Do("grants.list", new(), asH)!);                     // h holds no authority at all

        var conv = t.Id("conversations.create", new() { ["title"] = "sem org", ["participants"] = new JsonArray(ax) }, asH);
        t.Do("messages.send", new() { ["conversation_id"] = conv, ["body"] = "trabalhe" }, asH);
        t.Model.Fallback = () => ScriptedModel.Text("ok");
        await t.Drain();

        var runs = (JsonArray)t.Do("executions.list", new() { ["agent_id"] = ax })!;
        Assert.Contains(runs, r => r!["trigger"]!.ToString().StartsWith("message:"));  // AX ran (and spent X's resources) for h
        Assert.NotEmpty(t.Model.Calls);
    }

    [Fact] // finding 1b: a participant added later reads the whole history, from the first message
    public void Achado1b_ParticipantAddedLater_ReadsHistoryFromTheFirstMessage()
    {
        using var t = new Inst();
        var h1 = t.Do("principals.create_human", new() { ["name"] = "H1" })!["id"]!.ToString();
        var h2 = t.Do("principals.create_human", new() { ["name"] = "H2" })!["id"]!.ToString();
        var conv = t.Id("conversations.create", new() { ["title"] = "privada", ["participants"] = new JsonArray() }, t.As(h1));
        t.Do("messages.send", new() { ["conversation_id"] = conv, ["body"] = "antes de H2 entrar" }, t.As(h1));
        t.Do("conversations.add_participant", new() { ["conversation_id"] = conv, ["principal_id"] = h2 }, t.As(h1));   // no grant checked

        var items = (JsonArray)t.Do("messages.list", new() { ["conversation_id"] = conv }, t.As(h2))!["items"]!;
        Assert.Equal("antes de H2 entrar", items.Single()!["body"]!.ToString());
        Assert.Equal(1, (long)items.Single()!["seq"]!);
    }

    [Fact] // finding 2: with three agents every final reply wakes the other two; the two-agent bound does not hold
    public async Task Achado2_ThreeAgentsInOneConversation_ExceedTheTwoAgentBound_ForOneHumanMessage()
    {
        using var t = new Inst();
        var a = t.Agent("A", null, "messages.*"); var b = t.Agent("B", null, "messages.*"); var c = t.Agent("C", null, "messages.*");
        var conv = t.Id("conversations.create", new() { ["title"] = "tres", ["participants"] = new JsonArray(a, b, c) });
        t.Model.Fallback = () => ScriptedModel.Text("eco");
        t.Do("messages.send", new() { ["conversation_id"] = conv, ["body"] = "conversem" });
        await t.Drain(5000);

        var twoAgentBound = 2 * (t.P.Options.MaxChainDepth + 2);                        // the bound asserted for two agents in InstitutionTests
        Assert.True(t.Model.Calls.Count > twoAgentBound, $"model calls for one human message with 3 agents: {t.Model.Calls.Count} (two-agent bound {twoAgentBound})");
    }

    [Fact] // finding 3: a knowledge key is global across private memories
    public void Achado3_SameKeyInTwoPrivateMemories_IsRefused_AndTellsWhoseItIs()
    {
        using var t = new Inst();
        var a = t.Agent("A"); var b = t.Agent("B");
        t.Do("knowledge.write", new() { ["key"] = "preferencias", ["title"] = "A", ["content"] = "privado de A" }, t.As(a));
        var ex = Ex.Throws(() => t.Do("knowledge.write", new() { ["key"] = "preferencias", ["title"] = "B", ["content"] = "privado de B" }, t.As(b)), "scope_conflict");
        Assert.Contains("agent:" + a, ex.Message);                                      // B learns that A has a private key with that name
    }

    [Fact] // finding 4 (decision reserved, MAI-R13): without human acceptance, the assignee's own submission completes the mission
    public void Achado4_WithoutHumanAcceptance_TheAssigneesSubmissionAloneCompletesTheMission()
    {
        using var t = new Inst();
        var org = t.Org("O");
        var ag = t.Agent("Executor", org);
        var m = t.Id("missions.create", new() { ["organization_id"] = org, ["title"] = "tarefa", ["assignee_id"] = ag });
        var done = t.Do("missions.submit", new() { ["id"] = m, ["result"] = "pronto, confie" }, t.As(ag))!;
        Assert.Equal("done", done["state"]!.ToString());                               // no independent verification happened
    }
}
