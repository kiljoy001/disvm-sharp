# Draw fixtures

`drawtest.b` is the real Limbo source used by the headless Draw capstones.
`drawtest.dis` is compiled for 64-bit Dis; `drawtest32.dis` is the same source
compiled for 32-bit Dis.

64-bit build (purgatorio-64 host limbo):

```sh
cd DisVM.Tests/fixtures/draw
/home/scott/Repo/purgatorio-64/Linux/amd64/bin/limbo \
  -I /home/scott/Repo/purgatorio-64/module drawtest.b
```

32-bit build (purgatorio 386 host limbo):

```sh
cp drawtest.b /tmp/drawtest.b
mkdir -p /tmp/draw32 && cp drawtest.b /tmp/draw32/
cd /tmp/draw32
/home/scott/Repo/purgatorio/Linux/386/bin/limbo \
  -I /home/scott/Repo/purgatorio/module drawtest.b
cp drawtest.dis <repo>/DisVM.Tests/fixtures/draw/drawtest32.dis
```

Both images run through `DrawNative` in their matching `WordSize` and assert
the same pixels: red background, blue ellipse centre, white text pixels.

`tktest.b`/`tktest.dis` are the Tk command-surface probe (64-bit).
