using System.Text.Json.Nodes;
using Xunit;
using View = TeamsControl.TeamsPlugin.TeamsView;

namespace TeamsControl.Tests;

/// <summary>Freigeben, Ausklappen, Steuerung übernehmen, Kommentieren: Erkennung der Knöpfe und Aussehen.</summary>
public class ShareTests
{
    const string P = "com.github.bullworks-at.teamscontrol.";

    [Theory]
    [InlineData("Freigeben")]
    [InlineData("Inhalte freigeben (Strg+Umschalt+E)")]
    [InlineData("Teilen")]
    [InlineData("Share")]
    [InlineData("Share content")]
    [InlineData("Freigabe beenden")]
    [InlineData("Stop sharing")]
    public void Share_labels(string label) => Assert.Matches(TeamsClient.ShareNames, label);

    [Theory]
    [InlineData("Datei freigeben")]
    [InlineData("Link teilen")]
    [InlineData("Weitere Optionen")]
    public void Share_ignores_other_buttons(string label) => Assert.DoesNotMatch(TeamsClient.ShareNames, label);

    [Theory]
    [InlineData("Ausklappen")]
    [InlineData("Pop out")]
    [InlineData("Pop-out")]
    [InlineData("In neuem Fenster öffnen")]
    [InlineData("Open in new window")]
    public void PopOut_labels(string label) => Assert.Matches(TeamsClient.PopOutNames, label);

    [Theory]
    [InlineData("Steuerung übernehmen")]
    [InlineData("Steuerung anfordern")]
    [InlineData("Steuerung zurückgeben")]
    [InlineData("Take control")]
    [InlineData("Request control")]
    [InlineData("Release control")]
    public void Control_labels(string label) => Assert.Matches(TeamsClient.ControlNames, label);

    [Theory]
    [InlineData("Anmerkung starten")]
    [InlineData("Anmerkungen beenden")]
    [InlineData("Start annotation")]
    [InlineData("Annotate")]
    [InlineData("Kommentieren")]
    public void Annotate_labels(string label) => Assert.Matches(TeamsClient.AnnotateNames, label);

    [Theory]
    [InlineData("Vollbild")]
    [InlineData("Vollbildmodus")]
    [InlineData("Full screen")]
    [InlineData("Fullscreen")]
    public void FullScreen_labels(string label) => Assert.Matches(TeamsClient.FullScreenNames, label);

    [Theory]
    [InlineData("share", "share", "Freigeben")]
    [InlineData("popout", "popout", "Ausklappen")]
    [InlineData("control", "control", "Steuerung")]
    [InlineData("annotate", "annotate", "Kommentar")]
    public void Visible_only_in_meeting(string action, string image, string title)
    {
        var idle = new View(false, false, null, null);
        var chat = new View(false, true, null, null);
        var meeting = new View(true, false, false, false);
        Assert.False(TeamsPlugin.Visible(P + action, new JsonObject(), idle));
        Assert.False(TeamsPlugin.Visible(P + action, new JsonObject(), chat));
        Assert.Equal((image, title), TeamsPlugin.Look(P + action, new JsonObject(), meeting));
        Assert.Equal(("blank", ""), TeamsPlugin.Look(P + action, new JsonObject(), idle));
    }
}

public class AnswerHangupTests
{
    const string P = "com.github.bullworks-at.teamscontrol.";

    [Fact]
    public void Answer_key_is_green_to_answer_and_red_to_hang_up()
    {
        Assert.Equal(("answer", "Abheben"), TeamsPlugin.Look(P + "answer", new(), new View(false, false, null, null)));
        Assert.Equal(("leave", "Auflegen"), TeamsPlugin.Look(P + "answer", new(), new View(true, false, false, false)));
    }
}
