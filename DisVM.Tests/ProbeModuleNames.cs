using DisVM;
using System.Text;

namespace DisVM.Tests;

public class ProbeModuleNames
{
    [Fact]
    public void Probe()
    {
        var sb = new StringBuilder();
        string[] files =
        {
            "/home/scott/Repo/purgatorio/dis/lib/bufio.dis",
            "/home/scott/Repo/purgatorio/dis/lib/string.dis",
            "/home/scott/Repo/purgatorio/dis/lib/arg.dis",
            "/home/scott/Repo/purgatorio/dis/lib/dial.dis",
            "/home/scott/Repo/purgatorio/dis/sh.dis",
            "/home/scott/Repo/purgatorio-64/dis/lib/bufio.dis",
            "/home/scott/Repo/purgatorio-64/dis/lib/string.dis",
        };
        foreach (var f in files)
        {
            if (!File.Exists(f)) { sb.AppendLine($"MISSING {f}"); continue; }
            try
            {
                bool is64 = f.Contains("purgatorio-64");
                var m = DisModule.Load(f, is64 ? WordSize.Bits64 : WordSize.Bits32);
                sb.AppendLine($"{f}\n  Name={m.Name} LdtImportCount={m.LdtImportCount} ExternalLinkCount={m.ExternalLinkCount}");
                foreach (var l in m.ExternalLinks)
                    sb.AppendLine($"    ext: name={l.Name} sig={l.Signature:x}");
                for (int g = 0; g < m.LinkageDescriptors.Count; g++)
                {
                    var ldt = m.LinkageDescriptors[g];
                    sb.AppendLine($"    ldt[{g}]: imports=" + string.Join(",", ldt.Imports.Select(i => $"{i.Name}:{i.Signature:x}")));
                }
            }
            catch (Exception e)
            {
                sb.AppendLine($"ERR {f}: {e.Message}");
            }
        }
        File.WriteAllText("/tmp/opencode/probe.txt", sb.ToString());
        Assert.True(true);
    }
}
