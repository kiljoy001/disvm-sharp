implement KeyTest;

include "sys.m";
	sys: Sys;

include "keyring.m";
	kr: Keyring;
	IPint: import kr;

include "draw.m";

KeyTest: module
{
	init: fn(nil: ref Draw->Context, nil: list of string);
};

init(nil: ref Draw->Context, nil: list of string)
{
	sys = load Sys Sys->PATH;
	kr = load Keyring Keyring->PATH;
	if(kr == nil)
		raise "fail:load keyring";
	buf := array[3] of byte;
	buf[0] = byte 'a';
	buf[1] = byte 'b';
	buf[2] = byte 'c';
	dig := array[kr->SHA1dlen] of byte;
	kr->sha1(buf, len buf, dig, nil);
	if(dig[0] != byte 16ra9)
		raise "fail:sha1";
	if(kr->md5(buf, len buf, dig, nil) != nil)
		raise "fail:md5-state";
	a := IPint.inttoip(6);
	b := IPint.inttoip(7);
	if(a.add(b).iptoint() != 13)
		raise "fail:add";
	if(a.invert(IPint.inttoip(5)) == nil)
		raise "fail:invert";
	r := IPint.random(8, 16);
	n := r.bits();
	if(n < 8 || n > 16)
		raise "fail:random";
	sys->print("key-ok\n");
}
