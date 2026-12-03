implement DomCount;

include "sys.m";
include "draw.m";

# Resume DOM paths. Adjust here if the served tree changes.
TEXTPATH: con "/dom/html/body/div[1]/span[1]/text";
EVENTPATH: con "/dom/html/body/div[1]/button[1]/event";

DomCount: module
{
	init: fn(nil: ref Draw->Context, nil: list of string);
};

init(nil: ref Draw->Context, nil: list of string)
{
	sys := load Sys Sys->PATH;
	text := sys->open(TEXTPATH, Sys->OWRITE);
	if(text == nil)
		raise "fail:open text";
	event := sys->open(EVENTPATH, Sys->OREAD);
	if(event == nil)
		raise "fail:open event";

	buf := array[64] of byte;
	count := 0;
	for(;;) {
		n := sys->read(event, buf, len buf);
		if(n <= 0)
			break;
		count++;
		s := sys->sprint("%d", count);
		b := array of byte s;
		if(sys->write(text, b, len b) != len b)
			break;
	}
}
