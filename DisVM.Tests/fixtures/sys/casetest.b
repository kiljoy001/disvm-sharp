implement CaseTest;

include "sys.m";
	sys: Sys;

include "draw.m";

CaseTest: module
{
	init: fn(nil: ref Draw->Context, args: list of string);
};

init(nil: ref Draw->Context, argv: list of string)
{
	sys = load Sys Sys->PATH;
	argv = tl argv;
	case len argv {
	1 =>
		sys->print("one\n");
	2 =>
		sys->print("two\n");
	* =>
		sys->print("default\n");
	}
}
