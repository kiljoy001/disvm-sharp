implement BoundsTest;

include "sys.m";
	sys: Sys;

include "draw.m";

BoundsTest: module
{
	init: fn(nil: ref Draw->Context, nil: list of string);
};

Node: adt
{
	v: int;
};

idx(a: array of int, i: int): int
{
	return a[i];
}

init(nil: ref Draw->Context, nil: list of string)
{
	sys = load Sys Sys->PATH;
	a := array[3] of int;
	s := "abc";
	zero := 0;
	n: ref Node;
	na: array of int;
	l: list of int;
	{
		idx(a, 3);
	} exception e {
	"array bounds error" =>
		sys->print("index: %s\n", e);
	}
	{
		idx(a, -1);
	} exception e {
	"array*" =>
		sys->print("negative: %s\n", e);
	}
	{
		b := a[1:5];
		sys->print("not reached %d\n", len b);
	} exception e {
	"array bounds error" =>
		sys->print("slice: %s\n", e);
	}
	{
		sys->print("not reached %c\n", s[7]);
	} exception e {
	"array bounds error" =>
		sys->print("string index: %s\n", e);
	}
	{
		sys->print("not reached %d\n", 1 / zero);
	} exception e {
	"zero divide" =>
		sys->print("div: %s\n", e);
	}
	{
		sys->print("not reached %d\n", 1 % zero);
	} exception e {
	"zero divide" =>
		sys->print("mod: %s\n", e);
	}
	{
		sys->print("not reached %d\n", n.v);
	} exception e {
	"dereference of nil" =>
		sys->print("nil adt: %s\n", e);
	}
	{
		sys->print("not reached %d\n", na[zero]);
	} exception e {
	"array bounds error" =>
		sys->print("nil array index: %s\n", e);
	}
	{
		b := na[1:3];
		sys->print("not reached %d\n", len b);
	} exception e {
	"dereference of nil" =>
		sys->print("nil array slice: %s\n", e);
	}
	{
		sys->print("not reached %d\n", hd l);
	} exception e {
	"dereference of nil" =>
		sys->print("nil list hd: %s\n", e);
	}
	{
		sys->print("not reached %d\n", len array[zero - 1] of int);
	} exception e {
	"negative array size" =>
		sys->print("negative size: %s\n", e);
	}
	{
		sys->print("not reached %s\n", s[1:9]);
	} exception e {
	"array bounds error" =>
		sys->print("string slice: %s\n", e);
	}
	sys->print("done\n");
}
