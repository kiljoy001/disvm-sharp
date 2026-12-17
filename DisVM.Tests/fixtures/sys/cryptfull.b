implement CryptFull;

include "sys.m";
	sys: Sys;

include "ipints.m";
	ipints: IPints;

include "crypt.m";
	crypt: Crypt;
	DigestState: import crypt;

include "draw.m";

CryptFull: module
{
	init: fn(nil: ref Draw->Context, nil: list of string);
};

bytes(s: string): array of byte
{
	b := array[len s] of byte;
	for(i := 0; i < len s; i++)
		b[i] = byte s[i];
	return b;
}

hex(name: string, b: array of byte)
{
	sys->print("%s ", name);
	for(i := 0; i < len b; i++)
		sys->print("%2.2x", int b[i]);
	sys->print("\n");
}

init(nil: ref Draw->Context, nil: list of string)
{
	sys = load Sys Sys->PATH;
	crypt = load Crypt Crypt->PATH;
	if(crypt == nil)
		raise "fail:load crypt";

	abc := bytes("abc");
	fox := bytes("The quick brown fox jumps over the lazy dog");
	key := bytes("key");

	d1 := array[crypt->SHA1dlen] of byte;
	st := crypt->sha1(fox, len fox, d1, nil);
	sys->print("sha1state %d\n", st == nil);
	hex("sha1", d1);
	d2 := array[crypt->SHA224dlen] of byte;
	crypt->sha224(fox, len fox, d2, nil); hex("sha224", d2);
	d3 := array[crypt->SHA256dlen] of byte;
	crypt->sha256(fox, len fox, d3, nil); hex("sha256", d3);
	d4 := array[crypt->SHA384dlen] of byte;
	crypt->sha384(fox, len fox, d4, nil); hex("sha384", d4);
	d5 := array[crypt->SHA512dlen] of byte;
	crypt->sha512(fox, len fox, d5, nil); hex("sha512", d5);
	d6 := array[crypt->MD5dlen] of byte;
	crypt->md5(fox, len fox, d6, nil); hex("md5", d6);
	d7 := array[crypt->MD4dlen] of byte;
	crypt->md4(fox, len fox, d7, nil); hex("md4", d7);

	# incremental state and copy
	inc := crypt->sha1(abc, len abc, nil, nil);
	sys->print("incstate %d\n", inc != nil);
	inc2 := crypt->sha1(fox, len fox, d1, inc);
	sys->print("incdone %d\n", inc2 == nil);
	hex("incsha1", d1);
	base := crypt->sha1(abc, len abc, nil, nil);
	cp := base.copy();
	sys->print("copystate %d\n", cp != nil);
	crypt->sha1(abc, len abc, d1, cp);
	hex("copysha1", d1);

	# n truncation and bounds
	crypt->sha1(fox, 5, d1, nil); hex("sha1_5", d1);
	crypt->sha1(fox, -1, d1, nil); hex("sha1_neg", d1);
	crypt->sha1(abc, 100, d1, nil); hex("sha1_over", d1);
	small := array[4] of byte;
	crypt->sha256(fox, len fox, small, nil); hex("sha256_short", small);

	# HMACs
	hsha := array[20] of byte;
	hmst := crypt->hmac_sha1(fox, len fox, key, hsha, nil);
	sys->print("hmacsha1state %d\n", hmst == nil);
	hex("hmacsha1", hsha);
	hm1 := crypt->hmac_sha1(abc, len abc, key, nil, nil);
	sys->print("hmacincstate %d\n", hm1 != nil);
	hm2 := crypt->hmac_sha1(fox, len fox, key, hsha, hm1);
	sys->print("hmacincdone %d\n", hm2 == nil);
	hex("hmacsha1inc", hsha);
	crypt->hmac_sha1(fox, 4, key, hsha, nil); hex("hmacsha1_4", hsha);
	crypt->hmac_sha1(fox, -1, key, hsha, nil); hex("hmacsha1_neg", hsha);
	hmd := array[16] of byte;
	crypt->hmac_md5(fox, len fox, key, hmd, nil); hex("hmacmd5", hmd);
	hm3 := crypt->hmac_md5(abc, len abc, key, nil, nil);
	crypt->hmac_md5(fox, len fox, key, hmd, hm3); hex("hmacmd5inc", hmd);

	# RC4 basic, skip/back and bounds
	pt := bytes("Plaintext");
	rc := crypt->rc4setup(key);
	crypt->rc4(rc, pt, len pt);
	hex("rc4", pt);
	pt2 := bytes("Plaintext");
	rc2 := crypt->rc4setup(key);
	crypt->rc4skip(rc2, 10);
	crypt->rc4back(rc2, 4);
	crypt->rc4skip(rc2, 4);
	crypt->rc4(rc2, pt2, len pt2);
	hex("rc4skipback", pt2);
	pt3 := bytes("Plaintext");
	rc3 := crypt->rc4setup(key);
	crypt->rc4(rc3, pt3, -1);
	hex("rc4neg", pt3);
	crypt->rc4(rc3, pt3, 100);
	hex("rc4over", pt3);
	crypt->rc4skip(nil, 5);
	crypt->rc4back(nil, 5);
	crypt->rc4(nil, pt2, len pt2);
	crypt->rc4(rc3, nil, 3);

	# AES and DES helpers
	aeskey := array[16] of byte;
	aesiv := array[16] of byte;
	for(i := 0; i < 16; i++){
		aeskey[i] = byte i;
		aesiv[i] = byte (i + 1);
	}
	aespt := array[16] of byte;
	for(i = 0; i < 16; i++)
		aespt[i] = byte (i * 17);
	ast := crypt->aessetup(aeskey, aesiv);
	crypt->aescbc(ast, aespt, len aespt, crypt->Encrypt);
	hex("aesenc", aespt);
	aesct := array[16] of byte;
	for(i = 0; i < 16; i++)
		aesct[i] = aespt[i];
	bst := crypt->aessetup(aeskey, aesiv);
	crypt->aescbc(bst, aesct, len aesct, crypt->Decrypt);
	hex("aesdec", aesct);

	siv := array[4] of byte;
	sst := crypt->aessetup(aeskey, siv);
	spt := array[16] of byte;
	for(i = 0; i < 16; i++) spt[i] = byte (i * 17);
	crypt->aescbc(sst, spt, len spt, crypt->Encrypt); hex("aes_shortiv", spt);
	liv := array[20] of byte;
	for(i = 0; i < 20; i++) liv[i] = byte (i + 1);
	lst := crypt->aessetup(aeskey, liv);
	lpt := array[16] of byte;
	for(i = 0; i < 16; i++) lpt[i] = byte (i * 17);
	crypt->aescbc(lst, lpt, len lpt, crypt->Encrypt); hex("aes_longiv", lpt);

	# AES CBC chaining over two calls vs one call, encrypt and decrypt
	ap1 := array[16] of byte; ap2 := array[16] of byte;
	for(i = 0; i < 16; i++){ ap1[i] = byte (i * 17); ap2[i] = byte (255 - i * 9); }
	c1 := crypt->aessetup(aeskey, aesiv);
	crypt->aescbc(c1, ap1, 16, crypt->Encrypt);
	crypt->aescbc(c1, ap2, 16, crypt->Encrypt);
	hex("aes_chain1", ap1);
	hex("aes_chain2", ap2);
	whole := array[32] of byte;
	for(i = 0; i < 16; i++){ whole[i] = byte (i * 17); whole[i+16] = byte (255 - i * 9); }
	ws := crypt->aessetup(aeskey, aesiv);
	crypt->aescbc(ws, whole, 32, crypt->Encrypt);
	hex("aes_whole", whole);
	ds := crypt->aessetup(aeskey, aesiv);
	crypt->aescbc(ds, whole, 16, crypt->Decrypt);
	hex("aes_dechain1", whole);
	crypt->aescbc(ds, whole[16:], 16, crypt->Decrypt);
	hex("aes_dechain2", whole[16:]);
	ns := crypt->aessetup(aeskey, aesiv);
	zbuf := array[32] of byte;
	crypt->aescbc(ns, zbuf, 0, crypt->Encrypt);
	hex("aes_n0", zbuf);
	crypt->aescbc(ns, zbuf, 5, crypt->Encrypt);
	hex("aes_n5", zbuf);
	crypt->aescbc(ns, zbuf, 17, crypt->Encrypt);
	hex("aes_n17", zbuf);
	crypt->aescbc(nil, zbuf, 16, crypt->Encrypt);
	crypt->aescbc(ns, nil, 16, crypt->Encrypt);

	deskey := array[8] of byte;
	desiv := array[8] of byte;
	for(i = 0; i < 8; i++){ deskey[i] = byte (i + 2); desiv[i] = byte (i + 3); }
	dpt := array[8] of byte;
	for(i = 0; i < 8; i++) dpt[i] = byte (i * 21);
	dst := crypt->dessetup(deskey, desiv);
	crypt->desecb(dst, dpt, 8, crypt->Encrypt); hex("desecb", dpt);
	dst2 := crypt->dessetup(deskey, desiv);
	crypt->desecb(dst2, dpt, 8, crypt->Decrypt); hex("desecb_dec", dpt);

	dcp := array[8] of byte;
	for(i = 0; i < 8; i++) dcp[i] = byte (i * 21);
	dst3 := crypt->dessetup(deskey, desiv);
	crypt->descbc(dst3, dcp, 8, crypt->Encrypt); hex("descbc", dcp);
	dst4 := crypt->dessetup(deskey, desiv);
	crypt->descbc(dst4, dcp, 8, crypt->Decrypt); hex("descbc_dec", dcp);

	dsiv := array[3] of byte;
	dst5 := crypt->dessetup(deskey, dsiv);
	dp2 := array[8] of byte;
	for(i = 0; i < 8; i++) dp2[i] = byte (i * 21);
	crypt->descbc(dst5, dp2, 8, crypt->Encrypt); hex("des_shortiv", dp2);
	dliv := array[12] of byte;
	for(i = 0; i < 12; i++) dliv[i] = byte (i + 3);
	dst6 := crypt->dessetup(deskey, dliv);
	dp3 := array[8] of byte;
	for(i = 0; i < 8; i++) dp3[i] = byte (i * 21);
	crypt->descbc(dst6, dp3, 8, crypt->Encrypt); hex("des_longiv", dp3);

	# DES CBC chaining
	dp1 := array[8] of byte; dp4 := array[8] of byte;
	for(i = 0; i < 8; i++){ dp1[i] = byte (i * 21); dp4[i] = byte (200 - i * 7); }
	dc1 := crypt->dessetup(deskey, desiv);
	crypt->descbc(dc1, dp1, 8, crypt->Encrypt);
	crypt->descbc(dc1, dp4, 8, crypt->Encrypt);
	hex("des_chain1", dp1);
	hex("des_chain2", dp4);
	dwhole := array[16] of byte;
	for(i = 0; i < 8; i++){ dwhole[i] = byte (i * 21); dwhole[i+8] = byte (200 - i * 7); }
	dws := crypt->dessetup(deskey, desiv);
	crypt->descbc(dws, dwhole, 16, crypt->Encrypt);
	hex("des_whole", dwhole);
	dds := crypt->dessetup(deskey, desiv);
	crypt->descbc(dds, dwhole, 8, crypt->Decrypt);
	hex("des_dechain1", dwhole);
	crypt->descbc(dds, dwhole[8:], 8, crypt->Decrypt);
	hex("des_dechain2", dwhole[8:]);
	crypt->descbc(dws, dwhole, 5, crypt->Encrypt);
	crypt->descbc(nil, dwhole, 8, crypt->Encrypt);
	crypt->descbc(dws, nil, 8, crypt->Encrypt);

	# MD4 across padding boundaries
	for(n := 0; n <= 65; n++){
		if(n != 0 && n != 1 && n != 55 && n != 56 && n != 62 && n != 63 && n != 64 && n != 65)
			continue;
		buf := array[n] of byte;
		for(i = 0; i < n; i++)
			buf[i] = byte ((i * 37 + 11) & 255);
		md := array[16] of byte;
		crypt->md4(buf, len buf, md, nil);
		sys->print("md4_%d ", n);
		for(i = 0; i < 16; i++)
			sys->print("%2.2x", int md[i]);
		sys->print("\n");
	}

	sys->print("cryptfull-ok\n");
}
