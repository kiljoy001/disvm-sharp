implement MathFull;

include "sys.m";
	sys: Sys;

include "math.m";
	math: Math;

include "draw.m";

MathFull: module
{
	init: fn(nil: ref Draw->Context, nil: list of string);
};

p(name: string, x: real)
{
	sys->print("%s %ubx\n", name, math->realbits64(x));
}

pi(name: string, x: int)
{
	sys->print("%s %d\n", name, x);
}

init(nil: ref Draw->Context, nil: list of string)
{
	sys = load Sys Sys->PATH;
	math = load Math Math->PATH;
	if(math == nil)
		raise "fail:load math";

	p("sin", math->sin(0.5));
	p("cos", math->cos(-1.25));
	p("tan", math->tan(0.75));
	p("asin", math->asin(0.5));
	p("acos", math->acos(-0.25));
	p("atan", math->atan(2.0));
	p("sinh", math->sinh(1.5));
	p("cosh", math->cosh(-0.5));
	p("tanh", math->tanh(0.75));
	p("asinh", math->asinh(-2.0));
	p("acosh", math->acosh(2.5));
	p("atanh", math->atanh(0.25));
	p("exp", math->exp(1.25));
	p("expm1", math->expm1(0.125));
	p("log", math->log(7.5));
	p("log10", math->log10(1000.0));
	p("log1p", math->log1p(0.125));
	p("sqrt", math->sqrt(2.0));
	p("cbrt", math->cbrt(27.0));
	p("ceil", math->ceil(-1.25));
	p("floor", math->floor(-1.25));
	p("fabs", math->fabs(-3.5));
	p("rint1", math->rint(2.5));
	p("rint2", math->rint(3.5));
	p("erf", math->erf(0.75));
	p("erfneg", math->erf(-0.75));
	p("erfc", math->erfc(0.75));

	p("atan2", math->atan2(3.0, -2.0));
	p("pow", math->pow(2.0, 10.0));
	p("fmod", math->fmod(-7.5, 2.0));
	p("remainder", math->remainder(7.5, 2.0));
	p("hypot", math->hypot(3.0, 4.0));
	p("copysign", math->copysign(2.0, -0.0));
	p("fdim", math->fdim(1.5, 3.0));
	p("fdim2", math->fdim(3.0, 1.5));
	p("fmin", math->fmin(-2.0, 1.0));
	p("fmax", math->fmax(-2.0, 1.0));
	p("nextafter1", math->nextafter(2.0, 3.0));
	p("nextafter2", math->nextafter(2.0, 1.0));
	p("nextafter3", math->nextafter(-2.0, 3.0));
	p("nextafter4", math->nextafter(2.0, 2.0));
	p("nextafter5", math->nextafter(0.0, 1.0));

	pi("finite", math->finite(1.25));
	pi("finite2", math->finite(math->Infinity));
	pi("isnan", math->isnan(1.25));
	pi("isnan2", math->isnan(math->NaN));
	pi("ilogb", math->ilogb(12.0));
	p("pow10", math->pow10(3));
	p("scalbn", math->scalbn(1.5, 4));
	p("bits32real", math->bits32real(16r3f800000));
	p("bits64real", math->bits64real(big 16r3ff0000000000000));
	pi("realbits32", math->realbits32(2.5));
	sys->print("realbits64 %ubx\n", big math->realbits64(2.5));

	a := array[3] of real;
	a[0] = 1.0; a[1] = -2.0; a[2] = 3.0;
	b := array[3] of real;
	b[0] = 2.0; b[1] = 4.0; b[2] = -1.0;
	p("dot", math->dot(a, b));
	p("norm1", math->norm1(a));
	p("norm2", math->norm2(a));
	pi("iamax", math->iamax(a));

	b8 := array[16] of byte;
	x := array[2] of real;
	x[0] = 1.5; x[1] = -2.25;
	math->export_real(b8, x);
	for(i := 0; i < 16; i++)
		sys->print("export_real %d\n", int b8[i]);
	for(i = 0; i < 16; i++) b8[i] = byte 0;
	b8[0] = byte 16r3f; b8[1] = byte 16r80; b8[2] = byte 0; b8[3] = byte 0;
	math->import_real(b8, x);
	p("import_real0", x[0]);
	p("import_real1", x[1]);

	b4 := array[8] of byte;
	x[0] = 1.5; x[1] = -2.25;
	math->export_real32(b4, x);
	for(i = 0; i < 8; i++)
		sys->print("export_real32 %d\n", int b4[i]);
	for(i = 0; i < 8; i++) b4[i] = byte 0;
	b4[0] = byte 16r3f; b4[1] = byte 16r80; b4[2] = byte 0; b4[3] = byte 0;
	math->import_real32(b4, x);
	p("import_real32_0", x[0]);
	p("import_real32_1", x[1]);

	nums := array[2] of int;
	nums[0] = 16r01020304; nums[1] = -5;
	math->export_int(b4, nums);
	for(i = 0; i < 8; i++)
		sys->print("export_int %d\n", int b4[i]);
	for(i = 0; i < 8; i++) b4[i] = byte 0;
	b4[0] = byte 16rff; b4[1] = byte 16rff; b4[2] = byte 16rff; b4[3] = byte 16rfe;
	b4[7] = byte 9;
	nums[0] = 0; nums[1] = 0;
	math->import_int(b4, nums);
	pi("import_int0", nums[0]);
	pi("import_int1", nums[1]);

	small := array[2] of real;
	small[0] = 0.25; small[1] = 0.75;
	pi("iamaxsmall", math->iamax(small));
	tie := array[2] of real;
	tie[0] = 1.5; tie[1] = 1.5;
	pi("iamaxtie", math->iamax(tie));
	short := array[2] of real;
	short[0] = 1.0; short[1] = 2.0;
	p("dotmin", math->dot(a, short));
	pi("iamaxnil", math->iamax(nil));
	p("norm1nil", math->norm1(nil));
	p("norm2nil", math->norm2(nil));
	p("dotnil", math->dot(nil, a));
	pi("nextnanx", math->isnan(math->nextafter(math->NaN, 1.0)));
	pi("nextnany", math->isnan(math->nextafter(1.0, math->NaN)));
	p("nextzero", math->nextafter(0.0, 1.0));
	p("nextnegup", math->nextafter(-2.0, 3.0));
	p("nextnegdown", math->nextafter(-2.0, -3.0));
	p("nextposdown", math->nextafter(2.0, 1.0));
	{
		bb := array[3] of byte;
		math->export_real(bb, x);
		sys->print("badargs no\n");
	} exception {
		"invalid math argument" => sys->print("badargs invalid math argument\n");
	}
	{
		math->export_real(nil, x);
		sys->print("badargs2 no\n");
	} exception {
		"invalid math argument" => sys->print("badargs2 invalid math argument\n");
	}
	sys->print("mathfull-ok\n");
}
