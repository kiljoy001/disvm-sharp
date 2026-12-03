# 9P mount fixtures

`domtest.b` / `domtest32.dis`: opens `/dom/data/text`, writes `one`, blocks
reading `/dom/data/event`, then writes `two`. Built with:

```sh
/home/scott/Repo/purgatorio/Linux/386/bin/limbo \
  -I /home/scott/Repo/purgatorio/module domtest.b
```

`domcount.b` / `domcount32.dis`: resume DOM demo applet. It loops reading
`/dom/html/body/div[1]/button[1]/event` and writes the incrementing count to
`/dom/html/body/div[1]/span[1]/text`. Paths are constants at the top of the
source. Built with the same 32-bit limbo command.
