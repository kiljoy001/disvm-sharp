implement ArgTest;

include "sys.m";
	sys: Sys;

include "draw.m";

ArgTest: module
{
	init: fn(ctxt: ref Draw->Context, args: list of string);
};

init(ctxt: ref Draw->Context, argv: list of string)
{
	sys = load Sys Sys->PATH;
	if(ctxt != nil)
		raise "fail:ctxt-not-nil";
	argv = tl argv;
	if(len argv != 1 || hd argv != "x")
		raise "fail:argv";
	sys->print("arg-ok\n");
}
