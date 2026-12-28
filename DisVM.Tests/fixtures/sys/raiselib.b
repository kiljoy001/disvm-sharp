implement Raiselib;

include "raiselib.m";

thrower(s: string)
{
	raise s;
}

wrapped(s: string): string
{
	{
		thrower(s);
	} exception e {
	"fail:inner*" =>
		return "lib caught " + e;
	}
	return "lib none";
}
