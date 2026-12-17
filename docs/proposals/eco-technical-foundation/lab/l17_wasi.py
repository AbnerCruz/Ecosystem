"""L17: read-only synthetic WASI capability and bounded guest; not a command runner."""
from importlib.metadata import version
from pathlib import Path
from tempfile import TemporaryDirectory

import wasmtime as w

if not __debug__:
    raise SystemExit("run without Python optimization")

FILES = """(module
  (import "wasi_snapshot_preview1" "path_open"
     (func $open (param i32 i32 i32 i32 i32 i64 i64 i32 i32) (result i32)))
  (import "wasi_snapshot_preview1" "fd_read"
     (func $read (param i32 i32 i32 i32) (result i32)))
  (import "wasi_snapshot_preview1" "fd_close" (func $close (param i32) (result i32)))
  (memory (export "memory") 1 8)
  (data (i32.const 0) "fixture.txt")
  (func $open_fixture (param $rights i64) (result i32)
     (call $open (i32.const 3) (i32.const 0) (i32.const 0) (i32.const 11)
                 (i32.const 0) (local.get $rights) (i64.const 0) (i32.const 0) (i32.const 16)))
  (func (export "read_marker") (result i32) (local $status i32)
     (local.set $status (call $open_fixture (i64.const 2)))
     (if (local.get $status) (then (return (i32.sub (i32.const 0) (local.get $status)))))
     (i32.store (i32.const 24) (i32.const 64))
     (i32.store (i32.const 28) (i32.const 1))
     (local.set $status (call $read (i32.load (i32.const 16)) (i32.const 24) (i32.const 1) (i32.const 32)))
     (drop (call $close (i32.load (i32.const 16))))
     (if (local.get $status) (then (return (i32.sub (i32.const 0) (local.get $status)))))
     (if (i32.ne (i32.load (i32.const 32)) (i32.const 1)) (then (return (i32.const -100))))
     (i32.load8_u (i32.const 64)))
  (func (export "open_for_write") (result i32) (local $status i32)
     (local.set $status (call $open_fixture (i64.const 64)))
     (if (i32.eqz (local.get $status)) (then (drop (call $close (i32.load (i32.const 16))))))
     (local.get $status))
  (func (export "grow_one_page") (result i32) (memory.grow (i32.const 1)))
)"""
COMPUTE = """(module
  (func (export "finite") (result i32) (i32.const 17))
  (func (export "loop") (loop $again (br $again)))
)"""
ALLOWED = {("wasi_snapshot_preview1", name) for name in ("path_open", "fd_read", "fd_close")}


def lab():
    assert version("wasmtime") == "51.0.0"
    config = w.Config()
    config.consume_fuel = True
    engine = w.Engine(config)
    linker = w.Linker(engine)
    linker.define_wasi()
    files = w.Module(engine, FILES)
    compute = w.Module(engine, COMPUTE)
    assert {(entry.module, entry.name) for entry in files.imports} == ALLOWED
    assert not compute.imports

    def instantiate(module, input_dir=None, *, fuel=10_000, memory=65_536, mutable=False):
        assert {(entry.module, entry.name) for entry in module.imports} <= ALLOWED
        store = w.Store(engine)
        store.set_limits(memory_size=memory, memories=1, instances=1)
        store.set_fuel(fuel)
        sandbox = w.WasiConfig()
        if input_dir is not None:
            sandbox.preopen_dir(str(input_dir), "/input", fs_mutable=mutable)
        store.set_wasi(sandbox)
        return store, linker.instantiate(store, module).exports(store)

    with TemporaryDirectory(prefix="eco-wasi-fixtures-") as directory:
        root = Path(directory)
        a, b = root / "connected", root / "not-connected"
        a.mkdir()
        b.mkdir()
        (a / "fixture.txt").write_bytes(b"I-fixture-in\n")
        (b / "fixture.txt").write_bytes(b"O-fixture-out\n")
        bare, f = instantiate(files)
        assert f["read_marker"](bare) < 0
        print("PASS fixture read denied without a directory capability")

        scoped, f = instantiate(files, a)
        assert f["read_marker"](scoped) == ord("I")
        assert f["open_for_write"](scoped) != 0
        positive, positive_f = instantiate(files, b, mutable=True)
        assert positive_f["open_for_write"](positive) == 0
        assert (a / "fixture.txt").read_bytes() == b"I-fixture-in\n"
        assert (b / "fixture.txt").read_bytes() == b"O-fixture-out\n"
        print("PASS connected fixture visible; write access denied in read-only preopen and allowed by mutable control")

        other, other_f = instantiate(files, b)
        assert other_f["read_marker"](other) == ord("O")
        print("PASS control: different explicit directory supplies different fixture")

        roomy, roomy_f = instantiate(files, a, memory=131_072)
        assert roomy_f["grow_one_page"](roomy) == 1
        assert f["grow_one_page"](scoped) == -1
        print("PASS 64 KiB linear-memory limit denies growth; 128 KiB control allows one page")

        limited, limited_f = instantiate(compute, fuel=500)
        assert limited_f["finite"](limited) == 17
        try:
            limited_f["loop"](limited)
        except w.Trap as trap:
            assert trap.trap_code == w.TrapCode.OUT_OF_FUEL, trap
        else:
            raise AssertionError("sandbox did not stop compute fixture at fuel limit")
        fresh, fresh_f = instantiate(compute)
        assert fresh_f["finite"](fresh) == 17
        print("PASS compute-only guest exhausts instruction fuel; fresh instance still runs")
        print("PASS both fixture manifests have no socket, shell or environment imports")


if __name__ == "__main__":
    lab()
