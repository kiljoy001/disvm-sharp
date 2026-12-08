implement HostTest;

include "sys.m";
	sys: Sys;

include "draw.m";

HostTest: module
{
	init: fn(nil: ref Draw->Context, nil: list of string);
};

# docs/HOSTING.md H4: the Sys functions a host's own $Sys takes from SysNative.AddPure,
# with print and werrstr from the host.
init(nil: ref Draw->Context, nil: list of string)
{
	sys = load Sys Sys->PATH;
	ub := array of byte "xhé";
	n := sys->utfbytes(ub[1:], len ub - 1);
	(nt, l) := sys->tokenize("a b  c", " ");
	a := sys->aprint("%s=%d", "k", 7);
	buf := array[4] of byte;
	m := sys->char2byte(16r20ac, buf, 1);
	(c, w, ok) := sys->byte2char(buf[1:], 0);
	s := sys->sprint("%d %d %d %s %d %d %d %d", n, nt, len l, string a, m, c, w, ok);
	sys->werrstr("why");
	sys->print("%s %r\n", s);
}
