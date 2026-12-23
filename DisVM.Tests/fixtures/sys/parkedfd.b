implement Parkedfd;

# A read parked on host I/O, given an FD that only its own frame holds: the FD stays open
# until the read returns, as Inferno's frame type for Sys->read keeps it.
include "sys.m";
	sys: Sys;
include "draw.m";

Parkedfd: module
{
	init: fn(ctxt: ref Draw->Context, argv: list of string);
};

init(nil: ref Draw->Context, nil: list of string)
{
	sys = load Sys Sys->PATH;
	buf := array[4] of byte;
	sys->read(sys->fildes(0), buf, len buf);
}
