using Draw9.NineP;

namespace Draw9.Tests;

/// <summary>
/// A dungeon floor's scene names the burden the chronicle sealed there,
/// so the web view can dress the floor for it.  A new kind line clears
/// it, and anything but a short lower-case slug is ignored.
/// </summary>
public sealed class SceneBurdenTests
{
    [Fact]
    public void DungeonSceneCarriesItsBurden()
    {
        var scene = new Draw9Scene();
        Assert.True(scene.Apply("kind dungeon\nmap 3 1\nrow ...\nburden drowned-saint\n"));
        Assert.Equal("drowned-saint", scene.Burden);
    }

    [Fact]
    public void NewKindClearsTheBurden()
    {
        var scene = new Draw9Scene();
        scene.Apply("kind dungeon\nburden rust-choir\n");
        scene.Apply("kind town\nmap 3 1\nrow ...\n");
        Assert.Equal("", scene.Burden);
    }

    [Theory]
    [InlineData("burden Rust-Choir")]
    [InlineData("burden rust_choir")]
    [InlineData("burden ../etc")]
    [InlineData("burden aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa")]
    [InlineData("burden")]
    public void AMalformedBurdenIsIgnored(string line)
    {
        var scene = new Draw9Scene();
        scene.Apply("kind dungeon\nburden pale-brood\n");
        Assert.False(scene.Apply(line));
        Assert.Equal("pale-brood", scene.Burden);
    }

    [Fact]
    public void TownSceneCarriesItsTrouble()
    {
        var scene = new Draw9Scene();
        Assert.True(scene.Apply("kind town\nmap 3 1\nrow .K.\ntown blue-lamps\n"));
        Assert.Equal("blue-lamps", scene.Town);
        scene.Apply("kind dungeon\nmap 3 1\nrow ...\n");
        Assert.Equal("", scene.Town);
    }

    [Theory]
    [InlineData("town Blue-Lamps")]
    [InlineData("town ../x")]
    [InlineData("town")]
    public void AMalformedTroubleIsIgnored(string line)
    {
        var scene = new Draw9Scene();
        scene.Apply("kind town\ntown flood\n");
        Assert.False(scene.Apply(line));
        Assert.Equal("flood", scene.Town);
    }

    [Fact]
    public void TownSceneSaysWhereItsPlacesAre()
    {
        var scene = new Draw9Scene();
        Assert.True(scene.Apply("kind town\nmap 3 1\nrow .K.\nplace npc:town-gate 6 2 6 2\nplace barn 11 2 12 3\n"));
        Assert.Equal([new ScenePlace("npc:town-gate", 6, 2, 6, 2), new ScenePlace("barn", 11, 2, 12, 3)], scene.Places);
        scene.Apply("kind dungeon\nmap 3 1\nrow ...\n");
        Assert.Empty(scene.Places);
    }

    [Theory]
    [InlineData("place Well 1 1 1 1")]
    [InlineData("place well 1 1 1")]
    [InlineData("place well -1 1 1 1")]
    [InlineData("place well 2 1 1 1")]
    [InlineData("place well 1 1 1 999")]
    [InlineData("place ../x 1 1 1 1")]
    public void AMalformedPlaceIsIgnored(string line)
    {
        var scene = new Draw9Scene();
        scene.Apply("kind town\n");
        Assert.False(scene.Apply(line));
        Assert.Empty(scene.Places);
    }

    [Fact]
    public void ASceneKeepsNoMoreThanItsPlaces()
    {
        var scene = new Draw9Scene();
        var text = new System.Text.StringBuilder("kind town\n");
        for (int i = 0; i < Draw9Scene.MaxPlaces + 5; i++)
            text.Append("place p").Append(i).Append(" 1 1 1 1\n");
        scene.Apply(text.ToString());
        Assert.Equal(Draw9Scene.MaxPlaces, scene.Places.Count);
    }
}
