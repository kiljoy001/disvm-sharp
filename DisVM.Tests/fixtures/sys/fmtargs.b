implement FmtArgs;

include "sys.m";
	sys: Sys;

include "draw.m";

FmtArgs: module
{
	init: fn(nil: ref Draw->Context, nil: list of string);
};

# Argument layout: words, bigs and reals mixed in every order, so each one's
# alignment (xprint's va alignment) is exercised in both word sizes.
init(nil: ref Draw->Context, nil: list of string)
{
	sys = load Sys Sys->PATH;
	b := big 16r123456789;
	sys->print("a [%d %g %bd %s]\n", 7, 2.5, b, "str");
	sys->print("b [%bd %d %g %d]\n", b, 8, -0.125, 9);
	sys->print("c [%g %g %bd]\n", 0.5, 1.75, -b);
	sys->print("d [%s %g %c %bx %d]\n", "s", 100.0, 'z', b, -1);
	sys->print("e [%d %d %g %d %bd %d]\n", 1, 2, 3.5, 4, b, 5);
	sys->print("f [%*d %.*f %bd]\n", 6, 42, 2, 1.5, b);
	sys->print("g [%5.1f|%-8.2e|%bx|%q]\n", 2.25, 1024.0, b, "a b");
	sys->werrstr("oops");
	sys->print("h [%r][%10r][%d %r %g]\n", 3, 0.25);
	s := sys->sprint("%d %g %bd %s", 7, 2.5, b, "str");
	sys->print("i [%s]\n", s);
	sys->fprint(sys->fildes(1), "j [%bd %g %d]\n", b, 1.5, 6);
	sys->print("k [%d%%] [%c%c]\n", 50, 'o', 'k');
}
