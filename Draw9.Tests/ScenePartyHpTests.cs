using Draw9.NineP;

namespace Draw9.Tests;

/// <summary>
/// A battle scene carries the whole party's hit points, so the web
/// view's music can tell how the fight is going (Phantasy Star III
/// style: normal, losing and winning songs).  Fallen members count 0
/// toward the total; a new kind line clears it, as it does the party.
/// </summary>
public sealed class ScenePartyHpTests
{
    [Fact]
    public void BattleSceneCarriesPartyHp()
    {
        var scene = new Draw9Scene();
        Assert.True(scene.Apply("kind battle-dungeon\nrow abc\nparty warden\nhp 34 120\n"));
        Assert.Equal(34, scene.PartyHp);
        Assert.Equal(120, scene.PartyHpMax);
    }

    [Fact]
    public void NewKindClearsPartyHp()
    {
        var scene = new Draw9Scene();
        scene.Apply("kind battle-dungeon\nhp 34 120\n");
        scene.Apply("kind dungeon\nmap 3 1\nrow ...\n");
        Assert.Equal(0, scene.PartyHp);
        Assert.Equal(0, scene.PartyHpMax);
    }

    [Theory]
    [InlineData("hp 34 0")]
    [InlineData("hp 34 -5")]
    [InlineData("hp x 120")]
    [InlineData("hp 34 y")]
    [InlineData("hp 34")]
    public void AMalformedHpLineIsIgnored(string line)
    {
        var scene = new Draw9Scene();
        scene.Apply("kind battle-dungeon\nhp 10 100\n");
        Assert.False(scene.Apply(line));
        Assert.Equal(10, scene.PartyHp);
        Assert.Equal(100, scene.PartyHpMax);
    }

    [Theory]
    [InlineData("odds 47", 47)]
    [InlineData("odds -3", 0)]
    [InlineData("odds 140", 100)]
    [InlineData("odds x", -1)]
    [InlineData("odds", -1)]
    public void ABattleSceneCarriesTheOdds(string line, int want)
    {
        var scene = new Draw9Scene();
        Assert.Equal(-1, scene.Odds);
        scene.Apply("kind battle-dungeon\n");
        Assert.Equal(want >= 0, scene.Apply(line));
        Assert.Equal(want, scene.Odds);
        scene.Apply("kind dungeon\n");
        Assert.Equal(-1, scene.Odds);
    }

    [Theory]
    [InlineData("hp -3 100", 0)]
    [InlineData("hp 140 100", 100)]
    public void HpIsHeldWithinItsMaximum(string line, int want)
    {
        var scene = new Draw9Scene();
        scene.Apply("kind battle-dungeon\n");
        Assert.True(scene.Apply(line));
        Assert.Equal(want, scene.PartyHp);
        Assert.Equal(100, scene.PartyHpMax);
    }
}
