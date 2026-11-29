using System.Numerics;
using Lunet.Content;
using Lunet.Studio.Animation;

namespace Lunet.Tests;

public sealed class TimelineTests
{
    [Fact]
    public void DocumentEditsRoundTripThroughFrameworkWithTypedInterpolationAndEvents()
    {
        var editor = new TimelineEditor(TimelineEditor.InitialJson);
        editor.Settings("Porta", 2, AnimationWrap.PingPong);
        editor.AddTrack("porta", "rotação", AnimationValueType.Quaternion);
        editor.SetKey(0, 2, [0, 1, 0, 0], step: false, Ease.Linear);
        editor.AddTrack("porta", "quadro", AnimationValueType.Frame);
        editor.SetKey(1, 1, [3], step: false, Ease.Linear);
        editor.AddEvent(1, "Abrindo", """{"sound":"door"}""");
        editor.AddEvent(2, "Aberta", "");
        Assert.True(editor.Undo());
        Assert.True(editor.Redo());

        var reloaded = new TimelineEditor(editor.Source);
        var clip = reloaded.Clip;
        Assert.Equal([0d, 2d], reloaded.KeyTimes(0));
        Assert.Equal(0, clip.Tracks[1].Sample(0.9).X);
        Assert.Equal(3, clip.Tracks[1].Sample(1.0).X);
        Vector4 sample = clip.Tracks[0].Sample(clip.LocalTime(3));
        Assert.InRange(sample.Y, 0.7070f, 0.7072f);
        Assert.InRange(sample.W, 0.7070f, 0.7072f);
        var cues = clip.EventsBetween(0, 3).ToArray();
        Assert.Equal(["Abrindo", "Aberta", "Abrindo"], cues.Select(cue => cue.Name));
        Assert.Equal("door", cues[0].Payload.GetProperty("sound").GetString());
        Assert.Empty(clip.EventsBetween(3, 4));
        Assert.Equal("Abrindo", Assert.Single(clip.EventsBetween(4, 5)).Name);
    }

    [Fact]
    public void InvalidChangesPreserveSourceAndLoopReportsBothBoundaryCuesOnce()
    {
        var editor = new TimelineEditor(TimelineEditor.InitialJson);
        editor.Settings("Loop", 1, AnimationWrap.Loop);
        editor.AddTrack("atlas", "frame", AnimationValueType.Frame);
        var prior = editor.Source;
        Assert.Throws<InvalidDataException>(() => editor.SetKey(0, 0.5, [0.5f], false, Ease.Linear));
        Assert.Throws<InvalidDataException>(() => editor.AddTrack("atlas", "frame", AnimationValueType.Scalar));
        Assert.Equal(prior, editor.Source);

        editor.AddEvent(0, "Início", "");
        editor.AddEvent(1, "Fim", "");
        var clip = editor.Clip;
        Assert.Equal(["Início", "Fim", "Início", "Fim", "Início"], clip.EventsBetween(-0.1, 2).Select(cue => cue.Name));
        Assert.Empty(clip.EventsBetween(1, 1));
    }
}
