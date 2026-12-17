implement P9SysFull;

include "sys.m";
	sys: Sys;

include "sysclose.m";
	sysclose: SysClose;

include "draw.m";

P9SysFull: module
{
	init: fn(nil: ref Draw->Context, nil: list of string);
};

init(nil: ref Draw->Context, nil: list of string)
{
	sys = load Sys Sys->PATH;
	sysclose = load SysClose Sys->PATH;
	if(sysclose == nil)
		raise "fail:load close";

	data := array of byte "abcdef";
	data8 := array of byte "abcdefgh";
	neg3 := big (int data[0] - 100);
	old := sys->open("/dom/data/text", sys->OREAD);
	sysclose->close(old);
	old = sys->create("/dom", sys->ORDWR, 8r666);
	sys->print("createrootreuse %d\n", old == nil);
	old = sys->open("/dom/data/text", sys->OREAD);
	sysclose->close(old);
	old = sys->open("/dom/missing", sys->OREAD);
	sys->print("openmissingreuse %d\n", old == nil);
	sys->print("openmissingerr %d\n", len sys->sprint("%r") > 0);
	w := sys->open("/dom/data/text", sys->OWRITE);
	sys->print("openwrite %d\n", w != nil);
	sys->print("openwriteerr %d\n", len sys->sprint("%r"));
	if(w != nil){
		rv := 7;
		sys->print("write %d\n", sys->write(w, data, 3));
		rv = 7;
		rv = sys->fprint(w, "XY");
		sys->print("fprint %d\n", rv);
		sys->print("seek %d\n", int sys->seek(w, big 2, 0));
		z := array[2] of byte;
		z[0] = byte 16r5a; z[1] = byte 16r59;
		rv = 7;
		rv = sys->pwrite(w, z, 2, big 0);
		sys->print("pwrite %d\n", rv);
		rv = 7;
		rv = sys->pwrite(w, z, 2, neg3);
		sys->print("pwrite_neg %d\n", rv);
		sys->print("pread %d\n", sys->pread(w, z, 2, big 0));
		sys->print("closewrite %d\n", sysclose->close(w));
	}

	r := sys->open("/dom/data/text", sys->OREAD);
	sys->print("openread %d\n", r != nil);
	buf := array[16] of byte;
	if(r != nil){
		n := sys->read(r, buf, 16);
		sys->print("read %d %s\n", n, string buf[0:n]);
		sys->print("closeread %d\n", sysclose->close(r));
	}

	# Readn over a server that returns small chunks.
	sys->print("pwrite6 %d\n", 0);
	w2 := sys->open("/dom/data/text", sys->OWRITE);
	if(w2 != nil){
		sys->print("write6 %d\n", sys->write(w2, data8, 8));
		sys->print("closew2 %d\n", sysclose->close(w2));
	}
	rn := sys->open("/dom/data/text", sys->OREAD);
	if(rn != nil){
		rnbuf := array[10] of byte;
		n := sys->readn(rn, rnbuf, 6);
		sys->print("readn %d %s\n", n, string rnbuf[0:n]);
		neg := big (int data[0] - 98);
		sk := sys->seek(rn, neg, 0);
		sys->print("seekneg %bd\n", sk);
		n = sys->read(rn, rnbuf, 6);
		sys->print("seeknegread %d %s\n", n, string rnbuf[0:n]);
		sys->print("closern %d\n", sysclose->close(rn));
	}
	rn2 := sys->open("/dom/data/text", sys->OREAD);
	if(rn2 != nil){
		rn2buf := array[10] of byte;
		n2 := sys->readn(rn2, rn2buf, 10);
		sys->print("readn10 %d %s\n", n2, string rn2buf[0:n2]);
		sys->print("closern2 %d\n", sysclose->close(rn2));
	}

	# P9 read / readn / write / fprint / pwrite failures.
	fr := sys->open("/dom/failread", sys->OREAD);
	sys->print("openfailread %d\n", fr != nil);
	if(fr != nil){
		rval := 7;
		rval = sys->read(fr, buf, 6);
		sys->print("failread %d\n", rval);
		rval = 7;
		rval = sys->readn(fr, buf, 6);
		sys->print("failreadn %d\n", rval);
		sys->print("failreadnerr %d\n", len sys->sprint("%r") > 0);
		sys->print("closefr %d\n", sysclose->close(fr));
	}
	fw := sys->create("/dom/failwrite", sys->ORDWR, 8r666);
	sys->print("openfailwrite %d\n", fw != nil);
	if(fw != nil){
		rval := 7;
		rval = sys->write(fw, data, 2);
		sys->print("failwrite %d\n", rval);
		rval = 7;
		rval = sys->fprint(fw, "x");
		sys->print("failfprint %d\n", rval);
		rval = 7;
		rval = sys->pwrite(fw, data, 2, neg3);
		sys->print("failpwrite %d\n", rval);
		sys->print("closefw %d\n", sysclose->close(fw));
	}

	# Directory reads over P9, normal and failing.
	dr := sys->open("/dom/data", sys->OREAD);
	if(dr != nil){
		(n, dirs) := sys->dirread(dr);
		sys->print("dirread %d", n);
		if(n > 0)
			for(i := 0; i < n; i++)
				sys->print(" %s", dirs[i].name);
		sys->print("\n");
		sys->print("closedr %d\n", sysclose->close(dr));
	}
	fd := sys->open("/dom/faildir", sys->OREAD);
	if(fd != nil){
		pdr := sys->open("/dom/data", sys->OREAD);
		(n, dirs) := sys->dirread(pdr);
		(n, dirs) = sys->dirread(fd);
		sys->print("faildirread %d %d\n", n, dirs == nil);
		sysclose->close(pdr);
		sys->print("closefd %d\n", sysclose->close(fd));
	}

	# Stat path, fstat on a P9 descriptor, missing path.
	(rc, st) := sys->stat("/dom/data/text");
	sys->print("statpath %d %s %d\n", rc, st.name, st.mode);
	(rc, st) = sys->stat("/dom/missing");
	sys->print("statmissing %d\n", rc);
	sf := sys->open("/dom/data/text", sys->OREAD);
	if(sf != nil){
		(rc, st) = sys->fstat(sf);
		sys->print("fstat %d %s %d\n", rc, st.name, st.mode);
		sys->print("closesf %d\n", sysclose->close(sf));
	}

	# Create success and root/create failures.
	nf := sys->create("/dom/data/newfile", sys->ORDWR, 8r666);
	sys->print("create %d\n", nf != nil);
	if(nf != nil){
		sys->print("createerr %d\n", len sys->sprint("%r"));
		sys->print("cw %d\n", sys->write(nf, data, 3));
		sys->print("cfp %d\n", sys->fprint(nf, "QQ"));
		sys->print("closenf %d\n", sysclose->close(nf));
	}
	nf2 := sys->create("/dom", sys->ORDWR, 8r666);
	sys->print("createroot %d\n", nf2 == nil);
	sys->print("createrooterr %s\n", sys->sprint("%r"));
	nf3 := sys->create("/dom/nope/file", sys->ORDWR, 8r666);
	sys->print("createparent %d\n", nf3 == nil);
	sys->print("createparenterr %s\n", sys->sprint("%r"));

	cw := sys->create("/dom/data/wonly", sys->OWRITE, 8r666);
	sys->print("createw %d\n", cw != nil);
	if(cw != nil)
		sysclose->close(cw);
	cr := sys->create("/dom/data/ronly", sys->OREAD, 8r666);
	sys->print("creater %d\n", cr != nil);
	if(cr != nil)
		sysclose->close(cr);

	# Remove of a mounted path fails without touching the server namespace.
	sys->print("removemount %d\n", sys->remove("/dom/data/text"));

	sys->print("p9sysfull-ok\n");
}
