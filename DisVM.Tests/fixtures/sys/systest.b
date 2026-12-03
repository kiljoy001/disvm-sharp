implement SysTest;

include "sys.m";
include "draw.m";

SysTest: module
{
	init: fn(nil: ref Draw->Context, nil: list of string);
};

init(nil: ref Draw->Context, nil: list of string)
{
	sys := load Sys Sys->PATH;
	s := sys->sprint("%d:%d", 2, 3);
	if(s != "2:3")
		raise "fail:sprint";
	ub := array of byte "hé";
	if(sys->utfbytes(ub, len ub) != 3)
		raise "fail:utfbytes";
	(nil, l) := sys->tokenize("a b c", " ");
	if(len l != 3)
		raise "fail:tokenize";
	if(sys->pctl(0, nil) != 0)
		raise "fail:pctl";
}
