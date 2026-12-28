implement Runes;

include "sys.m";
	sys: Sys;

include "draw.m";

Runes: module
{
	init:	fn(nil: ref Draw->Context, nil: list of string);
};

show(what, s: string)
{
	o := what + ": " + string len s;
	for(i := 0; i < len s; i++)
		o += sys->sprint(" %x", s[i]);
	b := array of byte s;
	o += " |";
	for(i = 0; i < len b; i++)
		o += sys->sprint(" %.2x", int b[i]);
	sys->print("%s\n", o);
}

bytes(l: list of int): string
{
	n := 0;
	for(m := l; m != nil; m = tl m)
		n++;
	b := array[n] of byte;
	for(i := 0; i < n; i++){
		b[i] = byte hd l;
		l = tl l;
	}
	return string b;
}

which(s: string): string
{
	case s {
	"a" to "z" =>	return "low";
	"é" =>		return "e acute";
	"—" =>		return "dash";
	"日" to "本" =>	return "sun to book";
	}
	return "none";
}

init(nil: ref Draw->Context, nil: list of string)
{
	sys = load Sys Sys->PATH;
	show("literal", "TRAP — été 日本 😀");
	s := "SEALED — FIND";
	show("slice", s[7:8]);
	show("head", s[:6]);
	show("tail", s[9:]);
	show("add ascii", "é" + "x");
	show("add runes", "x" + "é");
	t := "abc";
	t[1] = 'é';
	show("insert", t);
	t[len t] = '日';
	show("extend", t);
	t[1] = 'b';
	show("back", t);
	show("bad", bytes(16r61 :: 16r82 :: 16r62 :: nil));
	show("cut", bytes(16r61 :: 16rE2 :: 16r82 :: nil));
	show("cut four", bytes(16r61 :: 16rF0 :: 16r9F :: 16r98 :: nil));
	show("lone end", bytes(16rE2 :: 16r41 :: 16r80 :: nil));
	show("overlong", bytes(16rC0 :: 16r80 :: 16r41 :: nil));
	sys->print("order %d %d %d %d\n", "z" < "é", "é" < "日", "é" == "é", "ab" < "a—");
	sys->print("case %s %s %s %s %s\n", which("é"), which("—"), which("月"), which("k"), which("É"));
	(n, l) := sys->tokenize("a—b日c", "—日");
	sys->print("tokens %d", n);
	for(; l != nil; l = tl l)
		sys->print(" %s", hd l);
	sys->print("\n");
	sys->print("[%5s] [%-5s] [%.2s] %c\n", "日本", "日本", "日本語", '—');
	sys->print("count %d\n", sys->fprint(sys->fildes(1), "é—\n"));
	sys->print("%s\n", string array of byte "日本語"[1:2]);
}
