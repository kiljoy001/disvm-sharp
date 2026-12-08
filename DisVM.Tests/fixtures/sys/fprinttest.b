implement FprintTest;

include "sys.m";
	sys: Sys;

include "draw.m";

FprintTest: module
{
	init: fn(nil: ref Draw->Context, nil: list of string);
};

init(nil: ref Draw->Context, nil: list of string)
{
	sys = load Sys Sys->PATH;
	fd := sys->fildes(2);
	if(fd == nil)
		raise "fail:fildes";
	if(sys->fprint(fd, "fprint-ok\n") < 0)
		raise "fail:fprint";
}
