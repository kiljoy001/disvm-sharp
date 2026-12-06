implement DirStat;

include "sys.m";
	sys: Sys;

include "draw.m";

DirStat: module
{
	init: fn(nil: ref Draw->Context, nil: list of string);
};

init(nil: ref Draw->Context, nil: list of string)
{
	sys = load Sys Sys->PATH;
	d := sys->open(".", Sys->OREAD);
	if(d == nil)
		raise "fail:open-dir";
	(n, a) := sys->dirread(d);
	if(n < 1 || a == nil)
		raise "fail:dirread";
	found := 0;
	for(i := 0; i < n; i++)
		if(a[i].name == "hello.txt")
			found = 1;
	if(!found)
		raise "fail:no-entry";
	(ok, st) := sys->stat("hello.txt");
	if(ok < 0)
		raise "fail:stat";
	if(st.length != big 5)
		raise "fail:length";
	if(st.name != "hello.txt")
		raise "fail:name";
	(ok2, sd) := sys->stat("sub");
	if(ok2 < 0 || (sd.mode & Sys->DMDIR) == 0)
		raise "fail:stat-dir";
	if(sys->bind("/sub", "/x", Sys->MREPL) < 0)
		raise "fail:bind";
	f := sys->open("/x/inner.txt", Sys->OREAD);
	if(f == nil)
		raise "fail:bind-open";
	buf := array[8] of byte;
	k := sys->read(f, buf, len buf);
	if(k != 5 || string buf[0:k] != "inner")
		raise "fail:bind-read";
	if(sys->unmount("/sub", "/x") < 0)
		raise "fail:unmount";
	if(sys->iounit(f) <= 0)
		raise "fail:iounit";
	(msize, ver) := sys->fversion(f, 8192, "9P2000");
	if(msize <= 0 || ver != "9P2000")
		raise "fail:fversion";
	sys->print("dirstat-ok\n");
}
