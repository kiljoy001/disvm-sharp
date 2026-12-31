using Draw9.NineP;

namespace Draw9.Tests;

/// <summary>
/// A floor of many levels says where each lies on its map and over the ground,
/// so the web view can stand them one on the other.
/// </summary>
public sealed class SceneLevelTests
{
    [Fact]
    public void AFloorSaysWhereItsLevelsAre()
    {
        var scene = new Draw9Scene();
        Assert.True(scene.Apply("kind dungeon\nlevel 0 0 39 29 0 0\nlevel 39 0 20 14 5 3\n"));
        Assert.Equal([new SceneLevel(0, 0, 39, 29, 0, 0), new SceneLevel(39, 0, 20, 14, 5, 3)], scene.Levels);
        scene.Apply("kind dungeon\n");
        Assert.Empty(scene.Levels);
    }

    [Theory]
    [InlineData("level 0 0 39 29 0")]
    [InlineData("level 0 0 0 29 0 0")]
    [InlineData("level -1 0 39 29 0 0")]
    [InlineData("level 0 0 97 29 0 0")]
    [InlineData("level a 0 39 29 0 0")]
    public void AMalformedLevelIsIgnored(string line)
    {
        var scene = new Draw9Scene();
        scene.Apply("kind dungeon\n");
        Assert.False(scene.Apply(line));
        Assert.Empty(scene.Levels);
    }

    [Fact]
    public void ThereAreTenAtTheMost()
    {
        var scene = new Draw9Scene();
        for (int i = 0; i < 12; i++) scene.Apply("level 0 0 5 5 0 0\n");
        Assert.Equal(Draw9Scene.MaxLevels, scene.Levels.Count);
    }

    [Fact]
    public void TheEyeMayBeAtTheTopOfATower()
    {
        var scene = new Draw9Scene();
        scene.Apply("camera 1500 30400 2500 0 0\n");
        Assert.Equal(30.4f, scene.Y, 3);
    }
}
