using Xunit;

namespace TeamsControl.Tests;

/// <summary>Tastennamen der Ersatz-Tastenkürzel (z. B. "ctrl+shift+m").</summary>
public class InputTests
{
    [Theory]
    [InlineData("ctrl", 0x11)]
    [InlineData("Strg", 0x11)]
    [InlineData("SHIFT", 0x10)]
    [InlineData(" alt ", 0x12)]
    [InlineData("win", 0x5B)]
    [InlineData("enter", 0x0D)]
    [InlineData("entf", 0x2E)]
    [InlineData("pos1", 0x24)]
    [InlineData("vol_up", 0xAF)]
    public void Named_keys(string name, int vk) => Assert.Equal(vk, Input.ParseKey(name));

    [Theory]
    [InlineData("F1", 0x70)]
    [InlineData("f5", 0x74)]
    [InlineData("F12", 0x7B)]
    [InlineData("F24", 0x87)]
    public void Function_keys(string name, int vk) => Assert.Equal(vk, Input.ParseKey(name));

    [Theory]
    [InlineData("m", 'M')]
    [InlineData("M", 'M')]
    [InlineData("k", 'K')]
    [InlineData("0", '0')]
    [InlineData("9", '9')]
    public void Letters_and_digits(string name, char vk) => Assert.Equal(vk, Input.ParseKey(name));

    [Theory]
    [InlineData("F25")]
    [InlineData("F0")]
    [InlineData("hyper")]
    [InlineData("")]
    public void Unknown_keys_throw(string name) => Assert.Throws<ArgumentException>(() => Input.ParseKey(name));

    [Theory]
    [InlineData("ctrl+shift+m")]
    [InlineData("ctrl+shift+o")]
    [InlineData("ctrl+shift+k")]
    [InlineData("ctrl+shift+h")]
    [InlineData("ctrl+shift+s")]
    public void Fallback_shortcuts_are_valid(string combo)
    {
        foreach (var k in combo.Split('+')) Input.ParseKey(k);
    }
}
