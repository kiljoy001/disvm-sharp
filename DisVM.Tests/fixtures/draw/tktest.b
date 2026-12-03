implement TkTest;

include "sys.m";
include "draw.m";
include "tk.m";

TkTest: module
{
	init: fn(nil: ref Draw->Context, nil: list of string);
};

init(nil: ref Draw->Context, nil: list of string)
{
	sys := load Sys Sys->PATH;
	tk := load Tk Tk->PATH;
	t := tk->toplevel(nil, "-borderwidth 2");
	cmd := chan of string;
	tk->namechan(t, cmd, "cmd");
	cfg := array[] of {
		"frame .f",
		"button .f.b1 -text Start -command {send cmd start}",
		"button .f.b2 -text Stop -command {send cmd stop}",
		"label .f.l -label {0:00:00}",
		"pack .f.b1 .f.b2 -side left",
		"pack .f .f.l",
		"update",
	};
	for(c := 0; c < len cfg; c++)
		tk->cmd(t, cfg[c]);
}
