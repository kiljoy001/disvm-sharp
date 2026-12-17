using Draw9.NineP;

namespace Draw9.Tests;

/// <summary>
/// The battle scene carries the party's callings so the web view
/// can stand the party on the stage, backs to the camera
/// (Phantasy Star layout).  The parser keeps them per scene
/// write: a new kind line clears the previous party.
/// </summary>
public sealed class ScenePartyTests
{
    [Fact]
    public void BattleSceneCarriesParty()
    {
        var scene = new Draw9Scene();
        scene.Apply("kind battle-dungeon\nmap 3 1\nrow abc\n"
            + "party warden wayfarer mender\n"
            + "camera 0 1550 2800 0 0\n");
        Assert.Equal(new[] { "warden", "wayfarer", "mender" }, scene.Party);
    }

    [Fact]
    public void NewKindClearsParty()
    {
        var scene = new Draw9Scene();
        scene.Apply("kind battle-dungeon\nrow abc\nparty warden\n");
        scene.Apply("kind dungeon\nmap 3 1\nrow ...\n");
        Assert.Empty(scene.Party);
    }
}
