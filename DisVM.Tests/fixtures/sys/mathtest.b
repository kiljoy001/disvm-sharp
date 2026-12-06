implement MathTest;

include "sys.m";
	sys: Sys;

include "math.m";
	math: Math;

include "draw.m";

MathTest: module
{
	init: fn(nil: ref Draw->Context, nil: list of string);
};

init(nil: ref Draw->Context, nil: list of string)
{
	sys = load Sys Sys->PATH;
	math = load Math Math->PATH;
	if(math == nil)
		raise "fail:load math";
	s := math->sin(0.0);
	x := math->fabs(s);
	if(x != 0.0)
		raise "fail:sin";
	if(math->finite(1.0) != 1)
		raise "fail:finite";
	if(math->isnan(0.0) != 0)
		raise "fail:isnan";
	sys->print("math-ok\n");
}
