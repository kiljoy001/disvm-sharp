implement DomTest;
include "draw.m";

include "sys.m";

DomTest: module
{
	init: fn(nil: ref Draw->Context, nil: list of string);
};

init(nil: ref Draw->Context, nil: list of string)
{
	sys := load Sys Sys->PATH;
	text := sys->open("/dom/data/text", Sys->OWRITE);
	if(text == nil)
		raise "fail:open text";
	one := array of byte "one";
	if(sys->write(text, one, len one) != len one)
		raise "fail:write one";
	event := sys->open("/dom/data/event", Sys->OREAD);
	if(event == nil)
		raise "fail:open event";
	buf := array[32] of byte;
	if(sys->read(event, buf, len buf) < 0)
		raise "fail:read event";
	two := array of byte "two";
	if(sys->write(text, two, len two) != len two)
		raise "fail:write two";
}
