implement CharTest;

include "sys.m";
	sys: Sys;

include "draw.m";

CharTest: module
{
	init: fn(nil: ref Draw->Context, nil: list of string);
};

init(nil: ref Draw->Context, nil: list of string)
{
	sys = load Sys Sys->PATH;
	buf := array[8] of byte;
	n := sys->char2byte(16r20ac, buf, 0);
	if(n != 3 || buf[0] != byte 16re2 || buf[1] != byte 16r82 || buf[2] != byte 16rac)
		raise "fail:char2byte";
	(c, w, ok) := sys->byte2char(buf, 0);
	if(c != 16r20ac || w != 3 || ok != 1)
		raise "fail:byte2char";
	if(sys->char2byte(int 'A', buf, 0) != 1 || buf[0] != byte 'A')
		raise "fail:ascii";
	(c2, w2, ok2) := sys->byte2char(buf, 0);
	if(c2 != int 'A' || w2 != 1 || ok2 != 1)
		raise "fail:byte2char-ascii";
	fd := sys->fildes(1);
	if(fd == nil || fd.fd != 1)
		raise "fail:fd-field";
	sys->print("char-ok\n");
}
