using CurtaSynth.Core;
using CurtaSynth.Hal;
using CurtaSynth.Ui;

namespace CurtaSynth.Engine.Tests;

public class NoteInputTests
{
    [Fact]
    public void OctaveChangeWhileHeld_ReleasesTheNoteThatWasStarted()
    {
        var engine = new FakeEngine();
        var input = new NoteInput(engine);

        input.Handle(ControlEvent.NoteEvent(69, true));
        input.ShiftOctave(+1);
        input.Handle(ControlEvent.NoteEvent(69, false));

        Assert.Equal([EngineCommand.NoteOn(69), EngineCommand.NoteOff(69)], engine.Sent);
    }

    [Fact]
    public void Octave_TransposesNewNotes()
    {
        var engine = new FakeEngine();
        var input = new NoteInput(engine);
        input.ShiftOctave(-1);
        input.Handle(ControlEvent.NoteEvent(69, true));
        Assert.Equal(EngineCommand.NoteOn(57), engine.Sent.Single());
        Assert.Equal(57, input.LastNote);
    }
}
