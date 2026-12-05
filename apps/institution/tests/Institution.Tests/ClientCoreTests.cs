using System.Text.Json.Nodes;
using Institution.ClientCore;

namespace Institution.Tests;

/// <summary>Lógica de jornada compartilhada pelos clientes (src/Institution.ClientCore): sem UI, sem servidor.
/// Estes testes fixam o comportamento que antes vivia preso às views Android; qualquer cliente novo reutiliza.</summary>
public class ClientCoreTests
{
    [Theory]
    [InlineData("in_progress", "em execução")]
    [InlineData("waiting_approval", "aguardando aprovação")]
    [InlineData("done", "concluída")]
    [InlineData("error", "com problemas")]
    [InlineData("estado_novo", "estado_novo")]
    public void State_label_is_plain_language_and_unknown_state_is_shown_as_is(string state, string label)
        => Assert.Equal(label, Labels.State(state));

    [Theory]
    [InlineData("done", Tone.Good)]
    [InlineData("failed", Tone.Bad)]
    [InlineData("waiting_approval", Tone.Warn)]
    [InlineData("in_progress", Tone.Info)]
    [InlineData("qualquer", Tone.Info)]
    public void State_tone_is_semantic_never_only_a_color(string state, Tone tone)
        => Assert.Equal(tone, Labels.StateTone(state));

    [Theory]
    [InlineData(null, "")]
    [InlineData("", "")]
    [InlineData("no_provider", "sem provedor de modelo")]
    [InlineData("rate_limited (429)", "limite do provedor (429), nova tentativa agendada")]
    [InlineData("budget_insufficient:org:abc", "orçamento insuficiente")]
    [InlineData("motivo_novo:x", "motivo_novo")]
    public void Wait_reason_is_translated_by_its_prefix(string? reason, string text)
        => Assert.Equal(text, Labels.Wait(reason));

    [Theory]
    [InlineData("manual", "iniciada por você")]
    [InlineData("trigger:t1", "agendamento")]
    [InlineData("outro", "outro")]
    public void Trigger_label(string t, string label) => Assert.Equal(label, Labels.Trigger(t));

    [Fact]
    public void Tool_family_has_plain_name_and_unknown_family_keeps_its_own_name()
    {
        Assert.Equal("Conversar", ToolFamilies.Family("messages").Name);
        Assert.Equal(("zzz", ""), ToolFamilies.Family("zzz"));
        Assert.Equal("tudo", ToolFamilies.ActionName("*"));
        Assert.Equal("Missões", ToolFamilies.ActionName("missions.*"));
        Assert.Equal("Missões: create", ToolFamilies.ActionName("missions.create"));
        Assert.Equal("Arquivos do espaço de trabalho: write file", ToolFamilies.ActionName("files.write_file"));
    }

    [Fact]
    public void Cost_is_absent_without_model_calls()
    {
        Assert.Null(CostText.Build(null));
        Assert.Null(CostText.Build(new JsonObject { ["model_calls"] = 0L }));
    }

    static JsonObject Cost(string statuses, string? amounts = null, bool partial = false, int unknown = 0, params string[] divergences)
        => new()
        {
            ["model_calls"] = 3L, ["input_tokens"] = 1200L, ["output_tokens"] = 300L,
            ["statuses"] = JsonNode.Parse(statuses),
            ["amounts"] = amounts == null ? new JsonObject() : JsonNode.Parse(amounts),
            ["partial"] = partial, ["unknown_parts"] = unknown,
            ["divergences"] = new JsonArray(divergences.Select(d => (JsonNode?)d).ToArray()),
        };

    [Fact]
    public void Cost_reported_shows_amount_and_source_and_usage()
    {
        var c = CostText.Build(Cost("[\"reported\"]", "{\"USD\":\"0.0021\"}"))!;
        Assert.Equal("3 chamadas ao modelo · 1.500 tokens".Replace(".", System.Globalization.CultureInfo.CurrentCulture.NumberFormat.NumberGroupSeparator), c.Usage);
        Assert.Equal("USD 0.0021 · informado pelo provedor", c.Cost);
    }

    [Fact]
    public void Cost_estimated_and_declared_free_have_their_own_source()
    {
        Assert.Equal("USD 2 · estimado pelos preços que você declarou", CostText.Build(Cost("[\"estimated\"]", "{\"USD\":\"2\"}"))!.Cost);
        Assert.Equal("0 · grátis, conforme você declarou", CostText.Build(Cost("[\"declared_free\"]"))!.Cost);
    }

    [Fact]
    public void Cost_unknown_is_never_a_fake_zero()
    {
        Assert.Equal("desconhecido: o provedor não informou e não há preço declarado", CostText.Build(Cost("[\"unknown\"]"))!.Cost);
        Assert.Equal("desconhecido: o provedor não informou e não há preço declarado", CostText.Build(Cost("[\"declared_free\",\"unknown\"]"))!.Cost);
    }

    [Fact]
    public void Cost_partial_and_divergences_are_carried_to_the_screen()
    {
        var c = CostText.Build(Cost("[\"estimated\",\"unknown\"]", "{\"USD\":\"1\"}", partial: true, unknown: 2, "custo informado difere do estimado"))!;
        Assert.EndsWith("(parcial: 2 parte(s) sem custo conhecido)", c.Cost);
        Assert.Equal(["custo informado difere do estimado"], c.Divergences);
    }

    [Fact]
    public void Api_error_text_is_human_by_code()
    {
        Assert.Equal("Sem conexão com o servidor. Mostrando dados salvos.", ErrorText.Human("offline", "x", 0));
        Assert.Equal("Sem permissão: nega isto", ErrorText.Human("forbidden", "nega isto", 403));
        Assert.Equal("Esta ação requer aprovação.", ErrorText.Human("approval_required", "", 409));
        Assert.Equal("Falha no servidor (500).", ErrorText.Human("http_500", " ", 500));
        Assert.Equal("Falha no servidor (offline_x).", ErrorText.Human("offline_x", "", 0));
        Assert.Equal("mensagem do servidor", ErrorText.Human("coisa", "mensagem do servidor", 400));
    }

    [Fact]
    public void Form_validation_requires_non_optional_fields_and_points_to_each_one()
    {
        IReadOnlyList<Q> qs =
        [
            new QText("name", "Nome"),
            new QOne("model", "Modelo", [new Choice("a", "A")]),
            new QText("note", "Nota", Optional: true),
            new QToggle("on", "Ligado"),
            new QText("url", "Endereço", Advanced: true),
        ];
        var r = FormRules.Validate(qs, new Dictionary<string, string> { ["name"] = "", ["model"] = "", ["note"] = "", ["on"] = "false", ["url"] = "" });
        Assert.False(r.Ok);
        Assert.Equal("Preencha “Nome”.", r.Errors["name"]);
        Assert.Equal("Escolha “Modelo”.", r.Errors["model"]);
        Assert.Equal("Preencha “Endereço”.", r.Errors["url"]);
        Assert.Equal("Há um problema: Nome; Modelo; Endereço.", r.Summary);
        Assert.True(r.OpenAdvanced);
        Assert.True(FormRules.Validate(qs, new Dictionary<string, string> { ["name"] = "x", ["model"] = "a", ["note"] = "", ["on"] = "true", ["url"] = "u" }).Ok);
    }

    [Fact]
    public void Form_label_marks_optional_fields_but_not_toggles()
    {
        Assert.Equal("Nota (opcional)", FormRules.LabelOf(new QText("n", "Nota", Optional: true)));
        Assert.Equal("Ligado", FormRules.LabelOf(new QToggle("t", "Ligado")));
        Assert.Equal("Nome", FormRules.LabelOf(new QText("n", "Nome")));
    }

    [Fact]
    public void Choice_search_matches_name_description_and_badge_ignoring_case()
    {
        Choice[] cs = [new("1", "Conversar", "Enviar mensagens"), new("2", "Internet", null, "web"), new("3", "Missões", "Criar")];
        Assert.Equal(["1"], ChoiceSearch.Filter(cs, "mensag").Select(c => c.Id));
        Assert.Equal(["2"], ChoiceSearch.Filter(cs, "WEB").Select(c => c.Id));
        Assert.Equal(3, ChoiceSearch.Filter(cs, "  ").Count);
        Assert.Empty(ChoiceSearch.Filter(cs, "zzz"));
        Assert.Equal("Escolher ›", ChoiceSearch.Summary(null));
        Assert.Equal("Internet · web  ›", ChoiceSearch.Summary(cs[1]));
        Assert.Equal("Nenhuma escolhida ›", ChoiceSearch.SummaryMany(cs, Array.Empty<string>()));
        Assert.Equal("Conversar, Missões  ›", ChoiceSearch.SummaryMany(cs, new[] { "1", "3" }));
        Assert.Equal("A, B, C, D e mais 1  ›", ChoiceSearch.SummaryMany(new[] { "a", "b", "c", "d", "e" }.Select(i => new Choice(i, i.ToUpperInvariant())).ToList(), new[] { "a", "b", "c", "d", "e" }));
    }

    [Fact]
    public void Model_choice_labels_price_as_reported_or_unknown_never_free_by_guess()
    {
        var paid = JsonNode.Parse("{\"id\":\"m1\",\"name\":\"Modelo 1\",\"tools\":true,\"context\":8000,\"description\":\"rápido\",\"price\":{\"status\":\"reported\",\"free\":false,\"in_per_mtok\":\"0.15\",\"out_per_mtok\":\"0.6\"}}")!;
        var c = ModelChoices.From(paid);
        Assert.Equal("m1", c.Id); Assert.Equal("Modelo 1", c.Name);
        Assert.Equal("US$ 0.15 / 0.6 por 1M (informado)", c.Badge);
        Assert.Equal("usa ferramentas · contexto 8000 · rápido", c.Description);
        var free = ModelChoices.From(JsonNode.Parse("{\"id\":\"m2\",\"price\":{\"status\":\"reported\",\"free\":true}}")!);
        Assert.Equal("grátis (informado)", free.Badge); Assert.Equal("m2", free.Name); Assert.Null(free.Description);
        var unk = ModelChoices.From(JsonNode.Parse("{\"id\":\"m3\",\"tools\":false}")!);
        Assert.Equal("preço desconhecido", unk.Badge); Assert.Equal("sem ferramentas", unk.Description);
    }

    [Fact]
    public void Fixed_options_cover_currencies_and_cost_policies()
    {
        Assert.Equal(["USD", "BRL", "EUR"], Options.Currencies.Select(c => c.Id));
        Assert.Equal(["priced", "declared_free", "unknown"], Options.CostPolicies.Select(c => c.Id));
    }

    [Fact]
    public void Time_text_shows_hour_today_and_date_otherwise()
    {
        var now = new DateTimeOffset(2026, 12, 5, 15, 0, 0, TimeSpan.FromHours(-3));
        Assert.Equal("09:30", TimeText.When("2026-12-05T12:30:00Z", now));
        Assert.Equal("04/12 22:10", TimeText.When("2026-12-05T01:10:00Z", now));
        Assert.Equal("", TimeText.When(null, now));
        Assert.Equal("", TimeText.When("lixo", now));
    }

    [Fact]
    public void Mission_row_names_the_assignee_and_organization_or_says_there_is_none()
    {
        var a = Rows.Mission(JsonNode.Parse("{\"title\":\"Escrever\",\"state\":\"review\",\"assignee_name\":\"Ana\",\"organization_name\":\"Casa\"}")!);
        Assert.Equal(new MissionRow("Escrever", "Ana · Casa", "review"), a);
        var b = Rows.Mission(JsonNode.Parse("{\"title\":\"X\",\"state\":\"open\"}")!);
        Assert.Equal("sem responsável", b.Subtitle);
    }
}
