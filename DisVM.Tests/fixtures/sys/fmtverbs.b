implement FmtVerbs;

include "sys.m";
	sys: Sys;

include "draw.m";

FmtVerbs: module
{
	init: fn(nil: ref Draw->Context, nil: list of string);
};

init(nil: ref Draw->Context, nil: list of string)
{
	sys = load Sys Sys->PATH;
	nils: string;
	z := 0.0;
	sys->print("ints [%x][%X][%o][%x][%d][%d]\n", -1, 255, 8, 16r7fffffff, 16r7fffffff, -2147483647-1);
	sys->print("big [%bx][%bd][%bo][%bX]\n", big -1, big 16r123456789, big 8, big 16r12abcdef0);
	sys->print("unsigned [%ud][%ux][%ubd][%uo]\n", -1, -1, big -1, -1);
	sys->print("pad [%5d][%-5d][%05d][%+d][%.3d][%8.3d][%-8.3d|][%08.3d]\n", 42, 42, 42, 42, 42, 42, 42, 42);
	sys->print("neg [%5d][%-5d][%05d][%+d][%.3d]\n", -42, -42, -42, -42, -42);
	sys->print("sharp [%#x][%#o][%#X][%#d][%#8x][%#08x]\n", 255, 8, 255, 5, 255, 255);
	sys->print("comma [%,d][%,bd][%,x]\n", 1234567, big 1234567, 4095);
	sys->print("zero [%d][%x][%o][%.0d][%5.0d]\n", 0, 0, 0, 0, 0);
	sys->print("star [%*d][%-*d][%.*d][%*.*d]\n", 6, 42, 6, 42, 4, 7, 8, 3, 7);
	sys->print("negstar [%*d]\n", -6, 42);
	sys->print("g [%g][%g][%g][%g][%g][%g]\n", 0.1, 1e10, 100000.0, 1e6, 1e7, 1.5e-5);
	sys->print("g2 [%g][%g][%.3g][%10g][%-10g|][%g][%g][%g]\n", 0.0, -2.5, 1234.5678, 2.5, 2.5, 123456789.0, 1e100, 0.0001);
	sys->print("g3 [%g][%g][%.10g][%.0g][%g][%g]\n", 1.0, 100.0, 1.0/3.0, 15.0, 0.00001, 0.000123456);
	sys->print("f [%f][%.2f][%8.3f][%-8.1f|][%.0f][%.0f][%.1f][%f][%f]\n", 3.14159, 3.14159, 3.14159, 3.14159, 0.5, 2.5, 0.05, 1e20, -0.5);
	sys->print("f2 [%f][%.3f][%10.2f][%010.2f][%+f]\n", 0.0, 1234.5678, -1.005, 2.5, 2.5);
	sys->print("e [%e][%.2e][%e][%e][%.0e][%12.3e|][%e]\n", 31415.9, 31415.9, 0.0, 1e-100, 5.0, 12345.6789, -1.0);
	sys->print("upper [%E][%.3E][%G][%G]\n", 31415.9, 31415.9, 1e-10, 1e10);
	sys->print("sign [%+g][%+f][%+e]\n", 1.5, 1.5, 1.5);
	sys->print("sharp [%#g][%#.0f][%#.3g][%#e]\n", 1.5, 3.0, 1.0, 1.0);
	sys->print("special [%g][%g][%g][%f][%e][%8g]\n", 1.0/z, -1.0/z, z/z, 1.0/z, -1.0/z, z/z);
	sys->print("prec [%.30f][%.40f][%.17g][%.20g]\n", 0.1, 0.1, 0.1, 0.1);
	sys->print("s [%s][%10s][%-10s|][%.2s][%10.2s][%s][%5s]\n", "hello", "hello", "hello", "hello", "hello", nils, nils);
	sys->print("q [%q][%q][%q][%q][%q][%8q][%-8q|][%q][%q]\n", "abc", "a b", "it's", "", nils, "ab", "a b", "tab\there", "\'");
	sys->print("qu [%q][%q][%q]\n", "é", "日 本", "x\ny");
	sys->print("utf [%s][%5s][%-5s|][%.1s]\n", "é日本", "日本", "日本", "日本");
	sys->print("c [%c][%5c][%-5c|][%c][%c]\n", 'a', 'b', 'c', 16r263a, 16r65e5);
	sys->print("pct [%%][%5%][%-5%|]\n");
	sys->print("mix [%g %d][%d %g %s]\n", 2.5, 7, 1, 0.5, "ok");
	sys->print("%d%%\n", 50);
}
