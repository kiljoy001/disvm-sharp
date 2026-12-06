implement ExcTest;

include "sys.m";
	sys: Sys;

include "draw.m";

ExcTest: module
{
	init: fn(nil: ref Draw->Context, nil: list of string);
};

init(nil: ref Draw->Context, nil: list of string)
{
	sys = load Sys Sys->PATH;
	{
		raise "boom";
	} exception {
	"boom" =>
		sys->print("caught\n");
	}
	sys->print("after\n");
}
