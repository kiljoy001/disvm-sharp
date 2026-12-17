using Draw9.NineP;

namespace Draw9.Tests;

public sealed class Draw9SceneExtraTests
{
    [Fact]
    public void Defaults_and_round_trip_text()
    {
        var s = new Draw9Scene();
        Assert.Equal("dungeon", s.Kind);
        Assert.Equal("", s.DropKind);
        Assert.Equal(-0.02f, s.Pitch);
        Assert.Equal(-1.8f, s.LightX);
        Assert.Equal(-4.0f, s.LightZ);
        Assert.Equal("kind dungeon\nroom 0\ncamera 0 1600 1500 0 -20\n" +
            "light -1800 2300 -4000 1000 550 200 2900\n", s.ToText());

        Assert.True(s.Apply("kind cave\nroom 3\ncamera 1234 0 0 0 0\n" +
            "light 100 200 300 0 0 0 0\n"));
        Assert.Equal("kind cave\nroom 3\ncamera 1234 0 0 0 0\n" +
            "light 100 200 300 0 0 0 0\n", s.ToText());

        var clone = s.Clone();
        Assert.NotSame(s, clone);
        Assert.Equal(s.Kind, clone.Kind);
        Assert.Equal(s.Room, clone.Room);
        Assert.Equal(s.X, clone.X);
        Assert.Equal(s.LightIntensity, clone.LightIntensity);
        Assert.Equal(s.ToText(), clone.ToText());
    }

    [Fact]
    public void Kind_party_and_leak_branches_and_reset()
    {
        var s = new Draw9Scene();
        Assert.False(s.Apply("kind dungeon"));
        Assert.True(s.Apply("kind CAVE"));
        Assert.Equal("cave", s.Kind);
        Assert.False(s.Apply("kind cave"));
        Assert.True(s.Apply("kind cave\nroom 1"));
        Assert.True(new Draw9Scene().Apply("room 1\nkind cave"));

        Assert.False(s.Apply("party"));
        Assert.True(s.Apply("party ONE"));
        Assert.Equal(new[] { "one" }, s.Party);
        Assert.True(s.Apply("party A B"));
        Assert.Equal(new[] { "a", "b" }, s.Party);
        Assert.True(s.Apply("leak 1 2 99"));
        Assert.Equal(new[] { (1, 2) }, s.Leaks);
        Assert.True(s.Apply("leak -3 4"));
        Assert.Equal(new[] { (1, 2), (-3, 4) }, s.Leaks);
        Assert.False(s.Apply("leak 1"));
        Assert.False(s.Apply("leak x y"));
        Assert.False(s.Apply("leak 1 x"));

        Assert.True(s.Apply("party c\nkind cave"));
        Assert.Empty(s.Leaks);
        Assert.Empty(s.Party);
    }

    [Fact]
    public void Drop_map_rows_and_bounds()
    {
        var s = new Draw9Scene();
        Assert.False(s.Apply("drow one"));
        Assert.True(s.Apply("dmap 2 2 cave"));
        Assert.Equal("cave", s.DropKind);
        Assert.True(s.Apply("drow ab\ndrow cd\ndrow ignored"));
        Assert.Equal(new[] { "ab", "cd" }, s.DropRows);
        Assert.False(s.Apply("drow again"));

        Assert.True(s.Apply("dmap 1 1"));
        Assert.Equal("", s.DropKind);
        Assert.Null(s.DropRows[0]);

        foreach (string bad in new[]
        {
            "dmap 0 1", "dmap 1 0", "dmap -1 1", "dmap 1 -1",
            "dmap 97 1", "dmap 1 97", "dmap 96 97",
        })
        {
            var b = new Draw9Scene();
            Assert.False(b.Apply(bad), bad);
        }

        Assert.True(s.Apply("dmap 96 96"));
        Assert.False(s.Apply("dmap"));
    }

    [Fact]
    public void Map_rows_and_bounds()
    {
        var s = new Draw9Scene();
        Assert.False(s.Apply("row one"));
        Assert.True(s.Apply("map 2 2"));
        Assert.Equal(2, s.MapW);
        Assert.Equal(2, s.MapH);
        Assert.True(s.Apply("row ab\nrow cd\nrow ignored"));
        Assert.Equal(new[] { "ab", "cd" }, s.MapRows);
        Assert.False(s.Apply("row again"));
        Assert.True(s.Apply("map 1 1"));
        Assert.Null(s.MapRows[0]);

        foreach (string bad in new[]
        {
            "map 0 1", "map 1 0", "map -1 1", "map 1 -1",
            "map 97 1", "map 1 97", "map 96 97",
        })
        {
            var b = new Draw9Scene();
            Assert.False(b.Apply(bad), bad);
        }

        Assert.True(s.Apply("map 96 96"));
        Assert.False(s.Apply("map"));
    }

    [Fact]
    public void Room_clamps_and_tracks_change()
    {
        var s = new Draw9Scene();
        Assert.False(s.Apply("room"));
        Assert.False(s.Apply("room nope"));
        Assert.False(s.Apply("room 0"));
        Assert.True(s.Apply("room 5"));
        Assert.Equal(5, s.Room);
        Assert.False(s.Apply("room 5"));
        Assert.True(s.Apply("room 100"));
        Assert.Equal(63, s.Room);
        Assert.True(s.Apply("room -100"));
        Assert.Equal(0, s.Room);
        Assert.True(s.Apply("kind cave\nroom 4"));
    }

    [Fact]
    public void Camera_each_field_changes_and_clamps()
    {
        static bool Fresh(string text) => new Draw9Scene().Apply(text);
        const string baseline = "camera 0 1600 1500 0 -20";
        Assert.False(Fresh(baseline));
        Assert.True(Fresh("camera 1 1600 1500 0 -20"));
        Assert.True(Fresh("camera 0 1700 1500 0 -20"));
        Assert.True(Fresh("camera 0 1600 1600 0 -20"));
        Assert.True(Fresh("camera 0 1600 1500 10 -20"));
        Assert.True(Fresh("camera 0 1600 1500 0 -30"));
        var stable = new Draw9Scene();
        Assert.True(stable.Apply("camera 1 1600 1500 0 -20"));
        Assert.False(stable.Apply("camera 1 1600 1500 0 -20"));

        var s = new Draw9Scene();
        Assert.True(s.Apply("kind cave\ncamera 2 1600 1500 0 -20"));
        Assert.False(s.Apply("camera"));
        Assert.False(s.Apply("camera 1 2 3 4"));

        Assert.True(s.Apply("camera 99999 -99999 -99999 99999 99999"));
        Assert.Equal(64f, s.X);
        Assert.Equal(0f, s.Y);
        Assert.Equal(-64f, s.Z);
        Assert.Equal(6.3f, s.Yaw);
        Assert.Equal(1.2f, s.Pitch);
        Assert.True(s.Apply("camera -99999 99999 99999 -99999 -99999"));
        Assert.Equal(-64f, s.X);
        Assert.Equal(10f, s.Y);
        Assert.Equal(64f, s.Z);
        Assert.Equal(-6.3f, s.Yaw);
        Assert.Equal(-1.2f, s.Pitch);
        Assert.True(s.Apply("camera -64000 0 -64000 -6300 -1200"));
        Assert.Equal(-64f, s.X);
        Assert.Equal(0f, s.Y);
        Assert.Equal(-64f, s.Z);
        Assert.Equal(-6.3f, s.Yaw);
        Assert.Equal(-1.2f, s.Pitch);
    }

    [Fact]
    public void Light_each_field_changes_and_clamps()
    {
        static bool Fresh(string text) => new Draw9Scene().Apply(text);
        const string baseline = "light -1800 2300 -4000 1000 550 200 2900";
        Assert.False(Fresh(baseline));
        Assert.True(Fresh("light 1000 2300 -4000 1000 550 200 2900"));
        Assert.True(Fresh("light -1800 1000 -4000 1000 550 200 2900"));
        Assert.True(Fresh("light -1800 2300 1000 1000 550 200 2900"));
        Assert.True(Fresh("light -1800 2300 -4000 99 550 200 2900"));
        Assert.True(Fresh("light -1800 2300 -4000 200 550 200 2900"));
        Assert.True(Fresh("light -1800 2300 -4000 1000 200 200 2900"));
        Assert.True(Fresh("light -1800 2300 -4000 1000 550 300 2900"));
        Assert.True(Fresh("light -1800 2300 -4000 1000 550 200 1000"));
        var stable = new Draw9Scene();
        Assert.True(stable.Apply("light 1000 2300 -4000 1000 550 200 2900"));
        Assert.False(stable.Apply("light 1000 2300 -4000 1000 550 200 2900"));

        var s = new Draw9Scene();
        Assert.True(s.Apply("kind cave\nlight 1000 0 0 0 0 0 0"));
        Assert.False(s.Apply("light"));
        Assert.False(s.Apply("light 1 2 3 4 5 6"));

        Assert.True(s.Apply("light 999999 -999999 999999 9999999 9999999 -9999999 9999999"));
        Assert.Equal(100f, s.LightX);
        Assert.Equal(-100f, s.LightY);
        Assert.Equal(100f, s.LightZ);
        Assert.Equal(4f, s.LightR);
        Assert.Equal(4f, s.LightG);
        Assert.Equal(0f, s.LightB);
        Assert.Equal(20f, s.LightIntensity);
        Assert.True(s.Apply("light -999999 999999 -999999 -9999999 -9999999 9999999 -9999999"));
        Assert.Equal(-100f, s.LightX);
        Assert.Equal(100f, s.LightY);
        Assert.Equal(-100f, s.LightZ);
        Assert.Equal(0f, s.LightR);
        Assert.Equal(0f, s.LightG);
        Assert.Equal(4f, s.LightB);
        Assert.Equal(0f, s.LightIntensity);
        Assert.True(s.Apply("light -100000 100000 -100000 4000 4000 4000 20000"));
        Assert.Equal(-100f, s.LightX);
        Assert.Equal(100f, s.LightY);
        Assert.Equal(-100f, s.LightZ);
        Assert.Equal(4f, s.LightR);
        Assert.Equal(4f, s.LightG);
        Assert.Equal(4f, s.LightB);
        Assert.Equal(20f, s.LightIntensity);
    }

    [Fact]
    public void Blank_and_unknown_lines_do_not_change()
    {
        var s = new Draw9Scene();
        Assert.False(s.Apply(""));
        Assert.False(s.Apply("\n   \n\t\n"));
        Assert.False(s.Apply("nonsense value"));
        Assert.False(s.Apply("party"));
        Assert.False(s.Apply("row"));
        Assert.False(s.Apply("drow"));
    }
}
