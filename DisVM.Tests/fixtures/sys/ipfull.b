implement IpFull;

include "sys.m";
	sys: Sys;

include "ipints.m";
	ip: IPints;
	IPint: import ip;

include "draw.m";

IpFull: module
{
	init: fn(nil: ref Draw->Context, nil: list of string);
};

bytesHex(name: string, b: array of byte)
{
	sys->print("%s", name);
	for(i := 0; i < len b; i++)
		sys->print(" %d", int b[i]);
	sys->print("\n");
}

init(nil: ref Draw->Context, nil: list of string)
{
	sys = load Sys Sys->PATH;
	ip = load IPints IPints->PATH;
	if(ip == nil)
		raise "fail:load ipints";

	a := IPint.strtoip("123456789012345678901234567890", 10);
	b := IPint.inttoip(-42);
	c := IPint.inttoip(7);
	sys->print("a10 %s\n", a.iptostr(10));
	sys->print("a16 %s\n", a.iptostr(16));
	sys->print("a2 %s\n", a.iptostr(2));
	sys->print("a8 %s\n", a.iptostr(8));
	sys->print("a36 %s\n", a.iptostr(36));
	sys->print("b10 %s\n", b.iptostr(10));
	sys->print("b16 %s\n", b.iptostr(16));
	sys->print("z16 %s\n", IPint.inttoip(0).iptostr(16));
	sys->print("badradix2 %s\n", a.iptostr(1));
	sys->print("badradix3 %s\n", a.iptostr(99));
	sys->print("parse16 %s\n", IPint.strtoip("ff", 16).iptostr(10));
	sys->print("parse2 %s\n", IPint.strtoip("1011", 2).iptostr(10));
	sys->print("parse36 %s\n", IPint.strtoip("z", 36).iptostr(10));
	sys->print("parseplus16 %s\n", IPint.strtoip("+1f", 16).iptostr(10));
	sys->print("parseneg16 %s\n", IPint.strtoip("-2a", 16).iptostr(10));
	sys->print("parsebad16 %s\n", IPint.strtoip("fg", 16).iptostr(10));
	sys->print("parsenil %s\n", IPint.strtoip(nil, 10).iptostr(10));
	sys->print("badparse %s\n", IPint.strtoip("not-a-number", 10).iptostr(10));
	sys->print("badradix %s\n", IPint.strtoip("1234", 99).iptostr(10));
	sys->print("int %d %d\n", IPint.inttoip(123).iptoint(), b.iptoint());
	sys->print("bits %d %d\n", a.bits(), IPint.inttoip(0).bits());
	sys->print("add %s\n", a.add(c).iptostr(10));
	sys->print("sub %s\n", a.sub(c).iptostr(10));
	sys->print("mul %s\n", a.mul(b).iptostr(10));
	sys->print("neg %s\n", b.neg().iptostr(10));
	sys->print("copy %s\n", a.copy().iptostr(10));
	sys->print("eq %d %d\n", a.eq(a.copy()), a.eq(b));
	sys->print("cmp %d %d %d\n", a.cmp(a.copy()), a.cmp(c), c.cmp(a));
	(q, r) := a.div(c);
	sys->print("div %s %s\n", q.iptostr(10), r.iptostr(10));
	sys->print("mod %s\n", a.mod(c).iptostr(10));
	sys->print("and %s\n", a.and(c).iptostr(10));
	sys->print("ori %s\n", a.ori(c).iptostr(10));
	sys->print("xor %s\n", a.xor(c).iptostr(10));
	sys->print("not %s\n", c.not().iptostr(10));
	sys->print("shl %s\n", c.shl(5).iptostr(10));
	sys->print("shr %s\n", a.shr(7).iptostr(10));
	sys->print("invert %s\n", c.invert(IPint.inttoip(11)).iptostr(10));
	sys->print("invertbad %d\n", c.invert(IPint.inttoip(14)) == nil);
	sys->print("expmod %s\n", IPint.inttoip(2).expmod(IPint.inttoip(10), IPint.inttoip(1000)).iptostr(10));

	sys->print("b64 %s\n", a.iptob64());
	sys->print("b64z %s\n", a.iptob64z());
	sys->print("b64rt %s\n", IPint.b64toip(a.iptob64()).iptostr(10));
	bytesHex("bytes", a.iptobytes());
	bytesHex("bebytes", a.iptobebytes());
	sys->print("bytesrt %s\n", IPint.bytestoip(a.iptobytes()).iptostr(10));
	bytes0 := array[0] of byte;
	sys->print("bytes0 %s\n", IPint.bytestoip(bytes0).iptostr(10));
	sys->print("addnil %s\n", a.add(nil).iptostr(10));
	sys->print("b64empty %s\n", IPint.b64toip("").iptostr(10));
	sys->print("bebytesrt %s\n", IPint.bebytestoip(a.iptobebytes()).iptostr(10));

	sys->print("rand0 %d\n", IPint.random(0).iptoint());
	sys->print("randneg %d\n", IPint.random(-5).iptoint());
	r8 := IPint.random(8);
	sys->print("rand8 %d\n", r8.bits() <= 8);
	r17 := IPint.random(17);
	sys->print("rand17 %d\n", r17.bits() <= 17);
	ok := 1;
	for(k := 0; k < 100; k++){
		r := IPint.random(1);
		if(r.bits() > 1 || r.iptoint() > 1) ok = 0;
	}
	sys->print("randloop1 %d\n", ok);
	ok = 1;
	for(k = 0; k < 100; k++){
		r := IPint.random(4);
		if(r.bits() > 4 || r.iptoint() > 15) ok = 0;
	}
	sys->print("randloop4 %d\n", ok);
	ok = 1;
	for(k = 0; k < 100; k++){
		r := IPint.random(9);
		if(r.bits() > 9 || r.iptoint() > 511) ok = 0;
	}
	sys->print("randloop9 %d\n", ok);
	any8 := 0;
	for(k = 0; k < 50; k++)
		if(IPint.random(8).iptoint() != 255) any8 = 1;
	sys->print("rand8not255 %d\n", any8);

	sys->print("ipfull-ok\n");
}
