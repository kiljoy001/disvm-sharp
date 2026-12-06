implement IPTest;

include "sys.m";
	sys: Sys;

include "ipints.m";
	ip: IPints;
	IPint: import ip;

include "draw.m";

IPTest: module
{
	init: fn(nil: ref Draw->Context, nil: list of string);
};

init(nil: ref Draw->Context, nil: list of string)
{
	sys = load Sys Sys->PATH;
	ip = load IPints IPints->PATH;
	if(ip == nil)
		raise "fail:load ipints";
	a := IPint.inttoip(6);
	b := IPint.inttoip(7);
	c := a.add(b);
	if(c.iptoint() != 13)
		raise "fail:add";
	q := a.mul(b);
	if(q.iptoint() != 42)
		raise "fail:mul";
	sys->print("ip-ok\n");
}
