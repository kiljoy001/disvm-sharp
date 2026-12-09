implement RealTest;

include "sys.m";
	sys: Sys;

include "math.m";
	math: Math;

include "draw.m";

RealTest: module
{
	init: fn(nil: ref Draw->Context, nil: list of string);
};

# Real constants in module data (DEFF): load.c's canontod takes each item's first word as the
# double's high half. Every value here has a nonzero high half and a zero or nonzero low half.
init(nil: ref Draw->Context, nil: list of string)
{
	sys = load Sys Sys->PATH;
	math = load Math Math->PATH;
	sixteen := 16.0;
	negative := -3.0;
	fraction := 0.1;
	sys->print("%d %d %d %d\n", int sixteen, int negative, int (fraction * 1000.0), int math->sqrt(sixteen));
	if(sixteen != 16.0 || fraction + fraction != 0.2)
		raise "fail:compare";
}
