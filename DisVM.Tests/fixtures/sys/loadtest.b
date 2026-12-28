implement LoadTest;

include "sys.m";
	sys: Sys;

include "draw.m";

# docs/HOSTING.md H7: each pair of arguments is a module type and a path; load the path as that
# type and print what the load gave.
Greet: module
{
	greet: fn(): string;
};

Nope: module
{
	nope: fn();
};

Typed: module
{
	greet: fn(n: int): string;
};

# Never called, so its import group is empty: loading it parses and instantiates only.
Only: module
{
	only: fn();
};

LoadTest: module
{
	init: fn(nil: ref Draw->Context, argv: list of string);
};

init(nil: ref Draw->Context, argv: list of string)
{
	sys = load Sys Sys->PATH;
	# Lives across the loop, so a load into it finds whatever the last one left.
	kept: Greet;
	for(argv = tl argv; argv != nil && tl argv != nil; argv = tl tl argv){
		path := hd tl argv;
		case hd argv {
		"greet" =>
			g := load Greet path;
			if(g == nil)
				sys->print("nil: %r\n");
			else
				sys->print("%s\n", g->greet());
		"nope" =>
			n := load Nope path;
			if(n == nil)
				sys->print("nil: %r\n");
			else
				n->nope();
		"typed" =>
			t := load Typed path;
			if(t == nil)
				sys->print("nil: %r\n");
			else
				sys->print("%s\n", t->greet(1));
		"kept" =>
			kept = load Greet path;
			if(kept == nil)
				sys->print("nil: %r\n");
			else
				sys->print("%s\n", kept->greet());
		"only" =>
			o := load Only path;
			if(o == nil)
				sys->print("nil: %r\n");
			else
				sys->print("loaded\n");
		}
	}
}
