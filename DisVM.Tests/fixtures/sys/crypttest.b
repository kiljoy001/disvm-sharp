implement CryptTest;

include "sys.m";
	sys: Sys;

include "ipints.m";
	ipints: IPints;

include "crypt.m";
	crypt: Crypt;

include "draw.m";

CryptTest: module
{
	init: fn(nil: ref Draw->Context, nil: list of string);
};

init(nil: ref Draw->Context, nil: list of string)
{
	sys = load Sys Sys->PATH;
	crypt = load Crypt Crypt->PATH;
	if(crypt == nil)
		raise "fail:load crypt";
	buf := array[3] of byte;
	buf[0] = byte 'a';
	buf[1] = byte 'b';
	buf[2] = byte 'c';
	dig := array[crypt->SHA1dlen] of byte;
	crypt->sha1(buf, len buf, dig, nil);
	if(dig[0] != byte 16ra9 || dig[19] != byte 16r9d)
		raise "fail:sha1";
	md := array[crypt->MD5dlen] of byte;
	crypt->md5(buf, len buf, md, nil);
	if(md[0] != byte 16r90 || md[15] != byte 16r72)
		raise "fail:md5";
	m4 := array[crypt->MD4dlen] of byte;
	crypt->md4(buf, len buf, m4, nil);
	if(m4[0] != byte 16ra4 || m4[15] != byte 16r9d)
		raise "fail:md4";
	key := array[3] of byte;
	key[0] = byte 'K';
	key[1] = byte 'e';
	key[2] = byte 'y';
	pt := array[9] of byte;
	plain := "Plaintext";
	for(i := 0; i < len pt; i++)
		pt[i] = byte plain[i];
	st := crypt->rc4setup(key);
	crypt->rc4(st, pt, len pt);
	if(pt[0] != byte 16rbb || pt[8] != byte 16rd3)
		raise "fail:rc4";
	# incremental SHA1: "a" then "bc"
	one := array[1] of byte;
	one[0] = byte 'a';
	rest := array[2] of byte;
	rest[0] = byte 'b';
	rest[1] = byte 'c';
	st2 := crypt->sha1(one, 1, nil, nil);
	st2 = crypt->sha1(rest, 2, dig, st2);
	if(st2 != nil || dig[0] != byte 16ra9)
		raise "fail:sha1-incr";

	# FIPS-197 AES-128 vector, CBC with a zero IV
	key2 := array[16] of byte;
	pt2 := array[16] of byte;
	iv := array[16] of byte;
	for(i = 0; i < 16; i++){
		key2[i] = byte i;
		pt2[i] = byte (i*16r11);
	}
	ast := crypt->aessetup(key2, iv);
	crypt->aescbc(ast, pt2, len pt2, crypt->Encrypt);
	want := "69c4e0d86a7b0430d8cdb78070b4c55a";
	for(j := 0; j < 16; j++){
		if(pt2[j] != byte (hexval(want[2*j])*16 + hexval(want[2*j+1])))
			raise "fail:aes";
	}
	sys->print("crypt-ok\n");
}

hexval(c: int): int
{
	if(c >= '0' && c <= '9')
		return c - '0';
	if(c >= 'a' && c <= 'f')
		return c - 'a' + 10;
	return c - 'A' + 10;
}
