implement Raisetest;

# An exception raised in a loaded module and caught in the module that called it, as sh catches
# what std's raise builtin raises.
include "sys.m";
	sys: Sys;
include "draw.m";
include "raiselib.m";
	lib: Raiselib;

Raisetest: module
{
	init: fn(ctxt: ref Draw->Context, argv: list of string);
};

init(nil: ref Draw->Context, nil: list of string)
{
	sys = load Sys Sys->PATH;
	lib = load Raiselib Raiselib->PATH;
	{
		lib->thrower("fail:oops");
	} exception e {
	"fail:*" =>
		sys->print("caught %s\n", e);
	}
	sys->print("%s\n", lib->wrapped("fail:inner one"));
	{
		sys->print("%s\n", lib->wrapped("fail:outer"));
	} exception e {
	"fail:*" =>
		sys->print("outer caught %s\n", e);
	}
	for(i := 0; i < 3; i++){
		{
			lib->thrower("fail:loop");
		} exception {
		"*" =>
			sys->print("loop %d\n", i);
		}
	}
	sys->print("done\n");
}
