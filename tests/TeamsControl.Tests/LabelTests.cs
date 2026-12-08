using Xunit;

namespace TeamsControl.Tests;

/// <summary>
/// Zustand aus den Beschriftungen der Teams-Knöpfe. Die Beschriftung nennt die Aktion,
/// also das Gegenteil des Zustands („Stummschaltung aufheben“ = gerade stumm).
/// </summary>
public class LabelTests
{
    [Theory]
    [InlineData("Stummschaltung aufheben", true)]
    [InlineData("Stummschaltung aufheben (Strg+Umschalt+M)", true)]
    [InlineData("Mikrofon einschalten", true)]
    [InlineData("Mikrofon wieder aktivieren", true)]
    [InlineData("Unmute", true)]
    [InlineData("Unmute (Ctrl+Shift+M)", true)]
    [InlineData("Stummschalten", false)]
    [InlineData("Stumm schalten", false)]
    [InlineData("Mikrofon ausschalten", false)]
    [InlineData("Mikrofon deaktivieren", false)]
    [InlineData("Mute", false)]
    [InlineData("Mute (Ctrl+Shift+M)", false)]
    public void Mic_label_gives_mute_state(string label, bool muted) =>
        Assert.Equal(muted, TeamsClient.ParseMuted(label));

    [Theory]
    [InlineData("")]
    [InlineData("Mikrofon")]
    [InlineData("Weitere Optionen")]
    public void Unknown_mic_label_gives_null(string label) => Assert.Null(TeamsClient.ParseMuted(label));

    [Fact]
    public void Missing_mic_label_gives_null() => Assert.Null(TeamsClient.ParseMuted(null));

    [Theory]
    [InlineData("Kamera ausschalten", true)]
    [InlineData("Kamera deaktivieren", true)]
    [InlineData("Video aus", true)]
    [InlineData("Turn camera off", true)]
    [InlineData("Kamera einschalten", false)]
    [InlineData("Kamera aktivieren", false)]
    [InlineData("Video ein", false)]
    [InlineData("Turn camera on", false)]
    public void Camera_label_gives_video_state(string label, bool on) =>
        Assert.Equal(on, TeamsClient.ParseVideoOn(label));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Kamera")]
    public void Unknown_camera_label_gives_null(string? label) => Assert.Null(TeamsClient.ParseVideoOn(label));

    [Theory]
    [InlineData("like", "like-button")]
    [InlineData("love", "heart-button")]
    [InlineData("heart", "heart-button")]
    [InlineData("applause", "applause-button")]
    [InlineData("laugh", "laugh-button")]
    [InlineData("wow", "surprised-button")]
    [InlineData("surprised", "surprised-button")]
    public void Reaction_maps_to_menu_item(string type, string id) =>
        Assert.Equal(id, TeamsClient.ReactionButton(type));

    [Fact]
    public void Unknown_reaction_gives_null() => Assert.Null(TeamsClient.ReactionButton("party"));
}
