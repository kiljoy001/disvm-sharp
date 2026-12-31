using System.Collections.Generic;
using System.Globalization;

namespace Draw9.NineP;

/// <summary>
/// Minimal scene state driven by a Dis client through
/// /dev/draw/&lt;id&gt;/scene.  Coordinates are milli-units on the wire
/// (integers) so a Limbo program can emit them without a real formatter.
/// </summary>
public sealed class Draw9Scene
{
    public int Room { get; private set; }
    public string Kind { get; private set; } = "dungeon";
    public int MapW { get; private set; }
    public int MapH { get; private set; }
    public string[] MapRows { get; private set; } = [];
    public string[] Party { get; private set; } = [];

    /// <summary>The whole party's hit points in a battle, fallen members counting 0.</summary>
    public int PartyHp { get; private set; }

    /// <summary>The most hit points the whole party could have; 0 when no hp line came.</summary>
    public int PartyHpMax { get; private set; }

    /// <summary>The party's part of the strength in a fight, in a hundred; -1 when no odds line came.</summary>
    public int Odds { get; private set; } = -1;

    /// <summary>
    /// The burden a dungeon floor shows, as the chronicle's slug ("rust-choir"),
    /// so the floor is dressed for what was sealed there; "" when none came.
    /// </summary>
    public string Burden { get; private set; } = "";

    /// <summary>The town's trouble, as the chronicle gives it ("ash-well"), or "" for none.</summary>
    public string Town { get; private set; } = "";

    /// <summary>
    /// Where the town's people and landmarks stand, as its streets put them: a name
    /// ("npc:town-gate", "well", "barn") and the cells it covers, x..x2 by y..y2.
    /// </summary>
    public IReadOnlyList<ScenePlace> Places => _places;

    private readonly List<ScenePlace> _places = [];

    /// <summary>The most places one scene keeps.</summary>
    public const int MaxPlaces = 64;

    /// <summary>
    /// A dungeon floor's levels, the ground first: each is cells of the map, and lies
    /// over the ground from a cell of it. None for a floor of one level.
    /// </summary>
    public IReadOnlyList<SceneLevel> Levels => _levels;

    private readonly List<SceneLevel> _levels = [];

    /// <summary>The most levels one scene keeps.</summary>
    public const int MaxLevels = 10;
    private int _mapRow;
    public string DropKind { get; private set; } = "";
    public string[] DropRows { get; private set; } = [];
    private int _dropRow;
    private readonly List<(int X, int Z)> _leaks = new();
    public IReadOnlyList<(int X, int Z)> Leaks => _leaks;
    public float X { get; private set; }
    public float Y { get; private set; } = 1.6f;
    public float Z { get; private set; } = 1.5f;
    public float Yaw { get; private set; }
    public float Pitch { get; private set; } = -0.02f;

    public float LightX { get; private set; } = -1.8f;
    public float LightY { get; private set; } = 2.3f;
    public float LightZ { get; private set; } = -4.0f;
    public float LightR { get; private set; } = 1.0f;
    public float LightG { get; private set; } = 0.55f;
    public float LightB { get; private set; } = 0.2f;
    public float LightIntensity { get; private set; } = 2.9f;

    public bool Apply(string text)
    {
        bool changed = false;
        foreach (string raw in text.Split('\n'))
        {
            string line = raw.Trim();
            if (line.Length == 0) continue;
            string[] p = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);

            switch (p[0])
            {
                case "kind" when p.Length >= 2:
                {
                    string k = p[1].ToLowerInvariant();
                    changed |= k != Kind;
                    Kind = k;
                    // A scene write starts with its kind line, so
                    // per-write drift state resets here.
                    _leaks.Clear();
                    Party = [];
                    PartyHp = 0;
                    PartyHpMax = 0;
                    Odds = -1;
                    Burden = "";
                    Town = "";
                    _places.Clear();
                    _levels.Clear();
                    break;
                }

                case "place" when p.Length >= 6:
                {
                    // A name of lower-case letters, digits, '-' and ':', and four
                    // cells on the map, the second corner not before the first.
                    string nm = p[1];
                    if (nm.Length > 32 || !nm.All(ch => ch is (>= 'a' and <= 'z') or (>= '0' and <= '9') or '-' or ':'))
                        break;
                    var n = new int[4];
                    bool ok = true;
                    for (int i = 0; i < 4 && ok; i++)
                        ok = int.TryParse(p[2 + i], NumberStyles.None, CultureInfo.InvariantCulture, out n[i]) && n[i] < 256;
                    if (!ok || n[2] < n[0] || n[3] < n[1] || _places.Count >= MaxPlaces)
                        break;
                    _places.Add(new ScenePlace(nm, n[0], n[1], n[2], n[3]));
                    changed = true;
                    break;
                }

                case "level" when p.Length >= 7:
                {
                    int[] c = new int[6];
                    bool ok = _levels.Count < MaxLevels;
                    for (int i = 0; ok && i < c.Length; i++)
                        ok = int.TryParse(p[i + 1], NumberStyles.None,
                            CultureInfo.InvariantCulture, out c[i]) && c[i] <= 96;
                    if (ok && c[2] > 0 && c[3] > 0)
                    {
                        _levels.Add(new SceneLevel(c[0], c[1], c[2], c[3], c[4], c[5]));
                        changed = true;
                    }
                    break;
                }

                case "town" when p.Length >= 2:
                {
                    // A slug, like the burden's.
                    string tw = p[1];
                    if (tw.Length <= 32 && tw.All(ch => ch is (>= 'a' and <= 'z') or '-'))
                    {
                        Town = tw;
                        changed = true;
                    }
                    break;
                }

                case "burden" when p.Length >= 2:
                {
                    // A slug: lower-case letters and hyphens, short.
                    string b = p[1];
                    if (b.Length <= 32 && b.All(ch => ch is (>= 'a' and <= 'z') or '-'))
                    {
                        Burden = b;
                        changed = true;
                    }
                    break;
                }

                case "odds" when p.Length >= 2:
                {
                    if (int.TryParse(p[1], NumberStyles.Integer,
                            CultureInfo.InvariantCulture, out int odds))
                    {
                        Odds = Math.Clamp(odds, 0, 100);
                        changed = true;
                    }
                    break;
                }
                case "hp" when p.Length >= 3:
                {
                    if (int.TryParse(p[1], NumberStyles.Integer,
                            CultureInfo.InvariantCulture, out int hp) &&
                        int.TryParse(p[2], NumberStyles.Integer,
                            CultureInfo.InvariantCulture, out int max) &&
                        max > 0)
                    {
                        PartyHpMax = max;
                        PartyHp = Math.Clamp(hp, 0, max);
                        changed = true;
                    }
                    break;
                }

                case "party" when p.Length >= 2:
                {
                    Party = p.Skip(1).Select(t => t.ToLowerInvariant()).ToArray();
                    changed = true;
                    break;
                }

                case "leak" when p.Length >= 3:
                {
                    if (int.TryParse(p[1], NumberStyles.Integer,
                            CultureInfo.InvariantCulture, out int lx) &&
                        int.TryParse(p[2], NumberStyles.Integer,
                            CultureInfo.InvariantCulture, out int lz))
                    {
                        _leaks.Add((lx, lz));
                        changed = true;
                    }
                    break;
                }

                case "dmap" when p.Length >= 3:
                {
                    if (int.TryParse(p[1], NumberStyles.Integer,
                            CultureInfo.InvariantCulture, out int dw) &&
                        int.TryParse(p[2], NumberStyles.Integer,
                            CultureInfo.InvariantCulture, out int dh) &&
                        dw > 0 && dh > 0 && dw <= 96 && dh <= 96)
                    {
                        DropKind = p.Length >= 4 ? p[3].ToLowerInvariant() : "";
                        DropRows = new string[dh];
                        _dropRow = 0;
                        changed = true;
                    }
                    break;
                }

                case "drow" when p.Length >= 2:
                {
                    if (_dropRow < DropRows.Length)
                    {
                        DropRows[_dropRow++] = p[1];
                        changed = true;
                    }
                    break;
                }

                case "map" when p.Length >= 3:
                {
                    if (int.TryParse(p[1], NumberStyles.Integer,
                            CultureInfo.InvariantCulture, out int mw) &&
                        int.TryParse(p[2], NumberStyles.Integer,
                            CultureInfo.InvariantCulture, out int mh) &&
                        mw > 0 && mh > 0 && mw <= 96 && mh <= 96)
                    {
                        MapW = mw;
                        MapH = mh;
                        MapRows = new string[mh];
                        _mapRow = 0;
                        changed = true;
                    }
                    break;
                }

                case "row" when p.Length >= 2:
                {
                    if (_mapRow < MapH)
                    {
                        MapRows[_mapRow++] = p[1];
                        changed = true;
                    }
                    break;
                }

                case "room" when p.Length >= 2:
                    if (int.TryParse(p[1], NumberStyles.Integer,
                        CultureInfo.InvariantCulture, out int room))
                    {
                        changed |= room != Room;
                        Room = Math.Clamp(room, 0, 63);
                    }
                    break;

                case "camera" when p.Length >= 6:
                {
                    float x = Milli(p[1]), y = Milli(p[2]), z = Milli(p[3]);
                    float yaw = Milli(p[4]), pitch = Milli(p[5]);
                    changed |= x != X || y != Y || z != Z || yaw != Yaw || pitch != Pitch;
                    X = Math.Clamp(x, -64f, 64f);
                    Y = Math.Clamp(y, 0f, 40f);
                    Z = Math.Clamp(z, -64f, 64f);
                    Yaw = Math.Clamp(yaw, -6.3f, 6.3f);
                    Pitch = Math.Clamp(pitch, -1.2f, 1.2f);
                    break;
                }

                case "light" when p.Length >= 8:
                {
                    float x = Milli(p[1]), y = Milli(p[2]), z = Milli(p[3]);
                    float r = Milli(p[4]), g = Milli(p[5]), b = Milli(p[6]);
                    float intensity = Milli(p[7]);
                    changed |= x != LightX || y != LightY || z != LightZ ||
                        r != LightR || g != LightG || b != LightB ||
                        intensity != LightIntensity;
                    LightX = Math.Clamp(x, -100f, 100f);
                    LightY = Math.Clamp(y, -100f, 100f);
                    LightZ = Math.Clamp(z, -100f, 100f);
                    LightR = Math.Clamp(r, 0f, 4f);
                    LightG = Math.Clamp(g, 0f, 4f);
                    LightB = Math.Clamp(b, 0f, 4f);
                    LightIntensity = Math.Clamp(intensity, 0f, 20f);
                    break;
                }
            }
        }
        return changed;
    }

    private static float Milli(string s) =>
        int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out int v)
            ? v / 1000f
            : 0f;

    public Draw9Scene Clone() => (Draw9Scene)MemberwiseClone();

    public string ToText() =>
        $"kind {Kind}\n" +
        $"room {Room}\n" +
        $"camera {M(X)} {M(Y)} {M(Z)} {M(Yaw)} {M(Pitch)}\n" +
        $"light {M(LightX)} {M(LightY)} {M(LightZ)} {M(LightR)} {M(LightG)} {M(LightB)} {M(LightIntensity)}\n";

    private static int M(float v) => (int)MathF.Round(v * 1000f);
}

/// <summary>One place in a town scene: what stands there, and the cells it covers.</summary>
public sealed record ScenePlace(string Name, int X, int Y, int X2, int Y2);

/// <summary>One level of a floor: its cells of the map, W by H from (X, Y), and the ground's cell under the first of them.</summary>
public sealed record SceneLevel(int X, int Y, int W, int H, int GroundX, int GroundY);
