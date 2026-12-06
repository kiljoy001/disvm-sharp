implement PipeWrite;

include "sys.m";
	sys: Sys;

include "draw.m";

PipeWrite: module
{
	init: fn(nil: ref Draw->Context, nil: list of string);
};

init(nil: ref Draw->Context, nil: list of string)
{
	sys = load Sys Sys->PATH;
	fds := array[2] of ref Sys->FD;
	if(sys->pipe(fds) < 0)
		raise "fail:pipe";
	msg := array of byte "hello";
	if(sys->write(fds[1], msg, len msg) != len msg)
		raise "fail:write";
	buf := array[8] of byte;
	n := sys->readn(fds[0], buf, len msg);
	if(n != len msg || string buf[0:n] != "hello")
		raise "fail:readn";
	fd := sys->create("/pwrite-test", Sys->ORDWR, 8r666);
	if(fd == nil)
		raise "fail:create";
	if(sys->pwrite(fd, array of byte "abc", 3, big 5) != 3)
		raise "fail:pwrite";
	b2 := array[8] of byte;
	n = sys->pread(fd, b2, 3, big 5);
	if(n != 3 || string b2[0:n] != "abc")
		raise "fail:pread";
	if(sys->werrstr("x") != 0)
		raise "fail:werrstr";
	sys->print("pipe-ok\n");
}
