implement AltTest;

include "sys.m";
	sys: Sys;

include "draw.m";

AltTest: module
{
	init: fn(nil: ref Draw->Context, nil: list of string);
};

sendone(c: chan of int, v: int)
{
	sys->sleep(10);
	c <-= v;
}

init(nil: ref Draw->Context, nil: list of string)
{
	sys = load Sys Sys->PATH;
	a := chan of int;
	b := chan of int;
	spawn sendone(a, 7);
	r := 0;
	alt {
	x := <-a =>
		r = x;
	<-b =>
		r = -1;
	}
	if(r != 7)
		raise "fail:alt";
	n := 0;
	alt {
	<-b =>
		n = 1;
	* =>
		n = 2;
	}
	if(n != 2)
		raise "fail:nbalt";
	sys->print("alt-ok\n");
}
