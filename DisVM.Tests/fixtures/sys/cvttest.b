implement Cvttest;

# The numbers at the start of a string, as cvtcw, cvtcl and cvtcf read them with strtol, strtoll
# and strtod; sh reads a wait message's pid so.
include "sys.m";
	sys: Sys;
include "draw.m";

Cvttest: module
{
	init: fn(ctxt: ref Draw->Context, argv: list of string);
};

init(nil: ref Draw->Context, nil: list of string)
{
	sys = load Sys Sys->PATH;
	for(l := "7 \"Sh\":" :: "  -42x" :: "+3" :: "abc" :: "" :: "99999999999" :: "-99999999999" :: nil; l != nil; l = tl l)
		sys->print("int %d\n", int hd l);
	for(l = "12345678901234 rest" :: "-9223372036854775809" :: "\t5" :: nil; l != nil; l = tl l)
		sys->print("big %bd\n", big hd l);
	for(l = "2.5e3x" :: "-.5" :: "1e" :: "." :: "inf" :: " 7." :: nil; l != nil; l = tl l)
		sys->print("real %g\n", real hd l);
}
