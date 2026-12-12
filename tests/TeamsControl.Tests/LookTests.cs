using System.Text.Json.Nodes;
using Xunit;
using View = TeamsControl.TeamsPlugin.TeamsView;

namespace TeamsControl.Tests;

/// <summary>Sichtbarkeit, Bild und Titel der Tasten je nach Teams-Zustand.</summary>
public class LookTests
{
    const string P = "com.github.bullworks-at.teamscontrol.";

    static readonly View Idle = new(InMeeting: false, ChatActive: false, IsMuted: null, IsVideoOn: null);
    static readonly View Chat = new(InMeeting: false, ChatActive: true, IsMuted: null, IsVideoOn: null);
    static View Meeting(bool? muted = false, bool? video = false) => new(true, false, muted, video);

    static JsonObject Settings(params (string key, string value)[] values)
    {
        var s = new JsonObject();
        foreach (var (k, v) in values) s[k] = v;
        return s;
    }

    static (string image, string? title) Look(string action, View v, JsonObject? s = null) =>
        TeamsPlugin.Look(P + action, s ?? new JsonObject(), v);

    [Theory]
    [InlineData("focus")]
    [InlineData("answer")]
    public void Focus_and_answer_are_always_visible(string action)
    {
        Assert.True(TeamsPlugin.Visible(P + action, new JsonObject(), Idle));
        Assert.Equal(("focus", "Teams\nnach vorne"), Look("focus", Idle));
        Assert.Equal(("answer", "Abheben"), Look("answer", Idle));
        Assert.True(TeamsPlugin.Visible(P + action, new JsonObject(), Meeting()));
    }

    [Theory]
    [InlineData("mute")]
    [InlineData("camera")]
    [InlineData("leave")]
    [InlineData("hand")]
    [InlineData("reaction")]
    [InlineData("emoji")]
    public void Meeting_keys_are_blank_without_meeting_or_chat(string action)
    {
        Assert.False(TeamsPlugin.Visible(P + action, new JsonObject(), Idle));
        Assert.Equal(("blank", ""), Look(action, Idle));
    }

    [Fact]
    public void Visibility_always_shows_key_without_meeting()
    {
        var s = Settings(("visibility", "always"));
        Assert.True(TeamsPlugin.Visible(P + "mute", s, Idle));
        Assert.Equal(("mute_idle", ""), Look("mute", Idle, s));
        Assert.Equal(("camera_idle", ""), Look("camera", Idle, s));
    }

    [Theory]
    [InlineData(true, "mute_off")]
    [InlineData(false, "mute_on")]
    [InlineData(null, "mute_idle")]
    public void Mute_image_follows_state(bool? muted, string image) =>
        Assert.Equal((image, ""), Look("mute", Meeting(muted: muted)));

    [Theory]
    [InlineData(true, "camera_on")]
    [InlineData(false, "camera_off")]
    [InlineData(null, "camera_idle")]
    public void Camera_image_follows_state(bool? video, string image) =>
        Assert.Equal((image, ""), Look("camera", Meeting(video: video)));

    [Fact]
    public void Leave_and_hand_in_meeting()
    {
        Assert.Equal(("leave", "Auflegen"), Look("leave", Meeting()));
        Assert.Equal(("hand", "Hand"), Look("hand", Meeting()));
    }

    [Theory]
    [InlineData("like", "reaction_like")]
    [InlineData("love", "reaction_love")]
    [InlineData("applause", "reaction_applause")]
    [InlineData("laugh", "reaction_laugh")]
    [InlineData("wow", "reaction_wow")]
    [InlineData("party", "reaction_like")]     // unbekannt → Daumen hoch
    public void Reaction_image_in_meeting(string reaction, string image) =>
        Assert.Equal((image, ""), Look("reaction", Meeting(), Settings(("reaction", reaction))));

    [Fact]
    public void Reaction_without_setting_is_like() =>
        Assert.Equal(("reaction_like", ""), Look("reaction", Meeting()));

    [Fact]
    public void Emoji_key_only_in_chat()
    {
        var s = Settings(("emoji", "👍"));
        Assert.Equal(("blank", ""), Look("emoji", Meeting(), s));
        Assert.Equal(("emoji_like", ""), Look("emoji", Chat, s));
    }

    [Fact]
    public void Hand_key_is_visible_in_chat_without_emoji()
    {
        Assert.True(TeamsPlugin.Visible(P + "hand", new JsonObject(), Chat));
        Assert.Equal(("hand", "Hand"), Look("hand", Chat));
    }

    [Fact]
    public void Reaction_key_in_chat_needs_emoji()
    {
        Assert.Equal(("blank", ""), Look("reaction", Chat));
        Assert.Equal(("emoji_love", ""), Look("reaction", Chat, Settings(("emoji", "❤️"))));
    }

    [Fact]
    public void Hand_key_with_emoji_types_emoji_in_chat() =>
        Assert.Equal(("emoji_party", ""), Look("hand", Chat, Settings(("emoji", "🎉"))));

    [Fact]
    public void Emoji_without_image_is_shown_as_text()
    {
        var s = Settings(("emoji", "§"));                     // kein Bild vorhanden
        Assert.Equal(("focus", "§"), Look("emoji", Chat, s));
    }

    [Fact]
    public void Unknown_action_is_blank() =>
        Assert.Equal(("blank", ""), Look("unknown", Meeting()));

    [Theory]
    [InlineData("😀", "emoji_1f600")]
    [InlineData("❤️", "emoji_2764")]                          // Variantenwähler FE0F fällt weg
    [InlineData("😶‍🌫️", "emoji_1f636-200d-1f32b")]
    [InlineData("👍🏽", "emoji_1f44d-1f3fd")]
    public void Emoji_file_name_from_codepoints(string emoji, string name) =>
        Assert.Equal(name, TeamsPlugin.EmojiFileName(emoji));
}
