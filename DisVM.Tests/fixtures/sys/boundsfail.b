implement BoundsFail;

include "sys.m";
	sys: Sys;

include "draw.m";

BoundsFail: module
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
	sys->print("before\n");
	a[3] = 1;
	sys->print("not reached\n");
}
