#!/bin/bash
# Makes DisVM/NativeFrames.cs: each native function's frame size and pointer map, from the
# runtime tables limbo -t writes for the 32-bit and the 64-bit Inferno trees, as libinterp's
# mkfile makes sysmod.h and its kin.
#
# usage: tools/native-frames.sh 32-bit-tree 64-bit-tree
# Each tree has its own limbo in Linux/386/bin or Linux/amd64/bin.
set -euo pipefail
t32=$1
t64=$2
here=$(cd "$(dirname "$0")/.." && pwd)
work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT

limbo() {
	local tree=$1
	if [ -x "$tree/Linux/386/bin/limbo" ]; then echo "$tree/Linux/386/bin/limbo"; else echo "$tree/Linux/amd64/bin/limbo"; fi
}

# module, and the .m file limbo -t reads it from, relative to libinterp
modules="Sys:../module/runt.m Math:../module/runt.m Draw:../module/runt.m Crypt:../module/runt.m IPints:../module/ipints.m Keyring:keyringif.m"
for bits in 32 64; do
	tree=$t32
	[ $bits = 64 ] && tree=$t64
	l=$(limbo "$tree")
	for entry in $modules; do
		m=${entry%%:*}
		f=${entry#*:}
		(cd "$tree/libinterp" && "$l" -t "$m" -I../module "$f") |
			awk -v m="$m" -F'[,{}]' '/^\t"/ { gsub(/[\t"]/, "", $1); map = ""; for (i = 7; i <= NF; i++) if ($i ~ /^0x/) map = map (map == "" ? "" : ", ") $i; print m "." $1 "\t" $4 "\t" map }' > "$work/$m.$bits"
	done
	cat "$work"/*."$bits" | sort > "$work/all.$bits"
done

out=$here/DisVM/NativeFrames.cs
{
	echo '// Made by tools/native-frames.sh from limbo -t on the 32-bit and 64-bit trees; do not edit.'
	echo 'namespace DisVM;'
	echo
	echo '/// <summary>'
	echo '/// Each native function'"'"'s frame as Inferno'"'"'s runtime tables give it (libinterp/sysmod.h and its'
	echo '/// kin): its size and pointer map in each word size, so that what a native call is given stays'
	echo '/// reachable while the call is parked. A size of 0 is a function of variable arguments, whose'
	echo '/// frame the caller makes with a type of its own.'
	echo '/// </summary>'
	echo 'internal static class NativeFrames'
	echo '{'
	echo '    public static readonly IReadOnlyDictionary<string, (int Size32, byte[] Map32, int Size64, byte[] Map64)> Table ='
	echo '        new Dictionary<string, (int, byte[], int, byte[])>(StringComparer.Ordinal)'
	echo '        {'
	join -t $'\t' -a 1 -a 2 -e MISSING -o 0,1.2,1.3,2.2,2.3 "$work/all.32" "$work/all.64" |
		awk -F'\t' '{ if ($2 == "MISSING" || $4 == "MISSING") { print "missing in one word size: " $1 > "/dev/stderr"; exit 1 } printf "            [\"%s\"] = (%s, [%s], %s, [%s]),\n", $1, $2, ($3 == "MISSING" ? "" : $3), $4, ($5 == "MISSING" ? "" : $5) }'
	echo '        };'
	echo '}'
} > "$out"
echo "wrote $out: $(grep -c '\["' "$out") functions"
