implement Selftest;

# docs/HOSTING.md H13: load of "$self" is the running module, sharing its data, as sh loads itself.
include "sys.m";
	sys: Sys;
include "draw.m";

Selftest: module
{
	init: fn(ctxt: ref Draw->Context, argv: list of string);
	count: fn(): int;
};

n := 0;

init(nil: ref Draw->Context, nil: list of string)
{
	sys = load Sys Sys->PATH;
	me := load Selftest "$self";
	if(me == nil){
		sys->print("no self: %r\n");
		return;
	}
	n = 40;
	sys->print("%d\n", me->count());
	sys->print("%d\n", n);
	other := load Selftest "$selfish";
	if(other == nil)
		sys->print("other: %r\n");
}

count(): int
{
	n++;
	return n + 1;
}
