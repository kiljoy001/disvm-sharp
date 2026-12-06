implement GeomTest;

include "sys.m";
include "draw.m";

GeomTest: module
{
	init: fn(nil: ref Draw->Context, nil: list of string);
};

init(nil: ref Draw->Context, nil: list of string)
{
	sys := load Sys Sys->PATH;
	draw := load Draw Draw->PATH;
	Display, Image, Point, Rect, Screen, Font: import draw;

	p := Point(1,2).add(Point(3,4));
	if(p.x != 4 || p.y != 6)
		raise "fail:add";
	if(!p.eq(Point(4,6)))
		raise "fail:eq";
	if(Point(9,8).sub(Point(1,2)).x != 8)
		raise "fail:sub";
	if(!Point(2,3).mul(4).eq(Point(8,12)))
		raise "fail:mul";
	if(!Point(8,12).div(4).eq(Point(2,3)))
		raise "fail:div";
	r := Rect((10,10),(0,0)).canon();
	if(r.dx() != 10 || r.dy() != 10)
		raise "fail:dxdy";
	if(!r.size().eq(Point(10,10)))
		raise "fail:size";
	if(!r.contains(Point(5,5)) || r.contains(Point(10,5)))
		raise "fail:contains";
	if(!Point(5,5).in(r))
		raise "fail:in";
	s := Rect((5,5),(20,20));
	if(!r.Xrect(s) || !r.inrect(Rect((0,0),(100,100))))
		raise "fail:rect-tests";
	(hit, ok) := r.clip(s);
	if(ok != 1 || !hit.eq(Rect((5,5),(10,10))))
		raise "fail:clip";
	if(!r.combine(s).eq(Rect((0,0),(20,20))))
		raise "fail:combine";
	if(!r.addpt(Point(1,2)).eq(Rect((1,2),(11,12))))
		raise "fail:addpt";
	if(!r.subpt(Point(1,2)).eq(Rect((-1,-2),(9,8))))
		raise "fail:subpt";
	if(!r.inset(2).eq(Rect((2,2),(8,8))))
		raise "fail:inset";
	d := draw->Display.allocate(nil);
	img := d.newimage(Rect((0,0),(16,16)), Draw->RGBA32, 0, Draw->White);
	scr := draw->Screen.allocate(img, d.white, 0);
	win := scr.newwindow(Rect((0,0),(8,8)), 0, Draw->Black);
	if(win == nil)
		raise "fail:newwindow";
	if(d.namedimage("screen") == nil)
		raise "fail:namedimage";
	red := d.rgb(255, 0, 0);
	img2 := d.newimage(Rect((0,0),(8,8)), Draw->RGBA32, 0, Draw->White);
	img2.draw(Rect((0,0),(8,8)), d.color(Draw->Blue), nil, Point(0,0));
	img2.line(Point(0,0), Point(7,0), 0, 0, 0, red, Point(0,0));
	buf := array[8*8*4] of byte;
	if(img2.readpixels(Rect((0,0),(8,8)), buf) <= 0)
		raise "fail:readpixels";
	if(img2.writepixels(Rect((0,0),(8,8)), buf) <= 0)
		raise "fail:writepixels";
	if(img2.origin(Point(0,0), Point(1,1)) < 0)
		raise "fail:origin";
	ft := draw->Font.open(d, "*default*");
	if(ft == nil || ft.width("abc") <= 0)
		raise "fail:fontwidth";
	sys->print("geom-ok\n");
}
