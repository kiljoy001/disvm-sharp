implement DrawTest;

include "sys.m";
include "draw.m";

DrawTest: module
{
	init: fn(nil: ref Draw->Context, nil: list of string);
};

init(nil: ref Draw->Context, nil: list of string)
{
	sys := load Sys Sys->PATH;
	draw := load Draw Draw->PATH;
	Display, Image, Point, Rect, Font: import draw;

	d := draw->Display.allocate(nil);
	img := d.newimage(Rect((0,0),(64,48)), Draw->RGBA32, 0, Draw->White);
	red := d.color(Draw->Red);
	blue := d.color(Draw->Blue);
	img.draw(Rect((0,0),(64,48)), red, nil, Point(0,0));
	img.fillellipse(Point(32,24), 16, 12, blue, Point(0,0));
	img.text(Point(4,4), d.white, Point(0,0), draw->Font.open(d, "*default*"), "hi");
	img.flush(Draw->Flushnow);
}
