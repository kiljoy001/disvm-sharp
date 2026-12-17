implement SleepMem;

include "sys.m";
	sys: Sys;
include "draw.m";

SleepMem: module
{
	init: fn(nil: ref Draw->Context, nil: list of string);
};

init(nil: ref Draw->Context, nil: list of string)
{
	sys = load Sys Sys->PATH;
	t0 := sys->millisec();
	r := sys->millisec();
	r = sys->sleep(10);
	sys->print("sleepret %d\n", r);
	t1 := sys->millisec();
	sys->print("delta %d\n", t1 - t0);
	r = sys->millisec();
	r = sys->sleep(-5);
	sys->print("negret %d\n", r);
	t2 := sys->millisec();
	sys->print("neg %d\n", t2 - t1);
}
