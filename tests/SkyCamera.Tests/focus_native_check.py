"""Execute the production C++ helper with local buffers, without any game access.

This is an algorithm check only. The managed x64-hook and WPF suites are separate.
Run after Skycamera/build-zoom-native.ps1 using a 64-bit Windows Python.
"""
import ctypes as C
import math
import pathlib
import struct

ROOT = pathlib.Path(__file__).resolve().parents[2]
DLL = C.WinDLL(str(ROOT / "diagnostics/sky-camera/zoom-native.dll"))
apply = DLL.ZoomSmooth
apply.argtypes = [C.c_void_p, C.c_uint64, C.c_uint64, C.c_float]
apply.restype = C.c_float
shared = C.create_string_buffer(4096)
camera = C.create_string_buffer(4096)
node = C.create_string_buffer(4096)
base, cam, nod = map(C.addressof, (shared, camera, node))
clock = [1000000, True]
checks = 0


@C.WINFUNCTYPE(C.c_int, C.POINTER(C.c_uint64))
def counter(output):
    output[0] = clock[0]
    return int(clock[1])


def put(address, form, *values):
    data = struct.pack("<" + form, *values)
    C.memmove(address, data, len(data))


def get(address, form):
    return struct.unpack("<" + form, C.string_at(address, struct.calcsize("<" + form)))


def check(value, message):
    global checks
    if not value:
        raise AssertionError(message)
    checks += 1
    print("PASS", message)


def norm(v):
    length = math.sqrt(sum(x*x for x in v))
    return tuple(x/length for x in v)


def near(a, b, tolerance=0.000003):
    return math.dist(a, b) < tolerance


def configure(distance=10, movement=False, cinematic=False, breathing=False):
    C.memset(base, 0, 4096)
    put(base+16, "QQ", 0x12340000, 0x12350000)
    put(base+64, "Q", C.cast(counter, C.c_void_p).value)
    put(base+128, "Q", 1000000)
    put(base+136, "ififfI", int(cinematic), 0.57, int(breathing), 0.02, 14/60, 1)
    put(base+264, "ifI", int(movement), 0.285, 1)
    put(base+392, "ifIIQ", 1, distance, 1, 0, 0x12360000)
    put(cam+0x38, "B", 4)
    clock[:] = [1000000, True]


def step(position=(0, 0, 0), direction=(0, 0, 1), time=1000000):
    clock[0] = time
    put(nod+0x130, "fffI", *position, 0x13572468)
    put(nod+0x140, "fffI", *direction, 0x12345678)
    value = apply(base, cam, nod, 0.9)
    return get(nod+0x140, "fff"), get(nod+0x130, "fff"), value


def target():
    return get(base+476, "fff")


def status():
    return get(base+404, "I")[0]


def recapture():
    put(base+400, "I", get(base+400, "I")[0]+1)


for fps in (30, 60, 90, 120, 144, 165, 240):
    configure()
    step()
    exact = True
    for frame in range(1, fps*6+1):
        phase = frame/(fps*6)*2*math.pi
        position = (math.sin(phase)*8, math.sin(phase*2)*3, 10-math.cos(phase)*10)
        output, actual, _ = step(position, (1, 0, 0), 1000000+round(frame*1000000/fps))
        exact &= near(output, norm(tuple(t-p for t, p in zip((0, 0, 10), actual))))
        exact &= target() == (0, 0, 10) and status() == 1
    check(exact, f"fixed world target remains centered throughout an orbit at {fps} FPS")
    check(get(nod+0x13C, "I")[0] == 0x13572468 and get(nod+0x14C, "I")[0] == 0x12345678,
          f"both native fourth vector lanes are preserved at {fps} FPS")

configure(movement=True, cinematic=True, breathing=True)
step()
output, actual, fov = step((10, 4, 0), (1, 0, 0), 1100000)
check(0 < actual[0] < 10 and 0 < actual[1] < 4, "native spatial smoothing continues while watching target")
check(near(output, norm(tuple(t-p for t, p in zip(target(), actual)))) and get(base+188, "I")[0] == 0,
      "look direction uses displayed smoothed position and takes priority over cinematic/breathing")
check(abs(fov-0.9) < 0.0000001, "fixed-point mode preserves original field of view")
kept = target()
put(base+140, "f", 0.8)
step((11, 4, 0), (-1, 0, 0), 1110000)
check(target() == kept, "unrelated motion setting changes do not move the world target")

configure()
step()
output, _, _ = step((3, 0, 0), (1, 0, 0), 1010000)
put(base+392, "i", -1)
busy, _, _ = step((3, 0, 0), (-1, 0, 0), 1020000)
check(busy == output and status() == 1, "busy publication preserves the displayed direction and target")
put(base+396, "f", 20)
recapture()
put(base+392, "i", 1)
step((3, 0, 0), (-1, 0, 0), 1030000)
check(near(target(), tuple(p+d*20 for p, d in zip((3, 0, 0), output)), 0.000006),
      "explicit retarget chooses along the visible view instead of hidden mouse input")

configure()
step()
output, _, _ = step((0, 0, 10), (1, 0, 0), 1010000)
check(output == (0, 0, 1) and status() == 3, "coincident target keeps last valid direction")
output, _, _ = step((1, 0, 10), (1, 0, 0), 1020000)
check(output == (-1, 0, 0) and status() == 1 and target() == (0, 0, 10),
      "moving away from target resumes the original point")

for mode in (0, 1, 2, 3, 5):
    configure()
    step()
    put(cam+0x38, "B", mode)
    output, _, _ = step((3, 0, 0), (1, 0, 0), 1010000)
    check(output == (1, 0, 0) and status() == 2, f"mode {mode} remains fully native")
    put(cam+0x38, "B", 4)
    output, _, _ = step((3, 0, 0), (1, 0, 0), 1020000)
    check(output == (1, 0, 0) and status() == 2, f"returning from mode {mode} requires explicit retarget")

for pause in (300000, 1600000, 6000000, 30000000):
    configure()
    step()
    kept = target()
    output, _, _ = step((3, 0, 0), (1, 0, 0), 1000000+pause)
    check(status() == 1 and target() == kept and near(output, norm((-3, 0, 10))),
          f"recording startup/stop pause of {pause} us retains the same world point")

for reason in ("scene", "context", "player", "node", "camera", "backward", "teleport", "clock", "invalid target", "invalid position"):
    configure()
    step()
    position, time = (3, 0, 0), 1010000
    if reason == "scene": put(base+408, "Q", 0x12360008)
    if reason == "context": put(base+16, "Q", 0x12340008)
    if reason == "player": put(base+24, "Q", 0x12350008)
    if reason == "node": put(base+416, "Q", nod+16)
    if reason == "camera": put(base+424, "Q", cam+16)
    if reason == "backward": time = 999999
    if reason == "teleport": position = (100, 0, 0)
    if reason == "clock": clock[1] = False
    if reason == "invalid target": put(base+476, "f", float("nan"))
    if reason == "invalid position": position = (float("nan"), 0, 0)
    output, _, _ = step(position, (1, 0, 0), time)
    check(output == (1, 0, 0) and status() == 2, f"{reason} invalidates target and preserves native direction")
    clock[1] = True
    step((3, 0, 0), (1, 0, 0), time+10000)
    check(status() == 2, f"{reason} never silently reselects a different world point")
    recapture()
    step((3, 0, 0), (1, 0, 0), time+20000)
    check(status() == 1, f"explicit retarget recovers from {reason}")

for invalid in (0, 201, float("nan"), float("inf")):
    configure(invalid)
    output, _, _ = step(direction=(1, 0, 0))
    check(output == (1, 0, 0) and status() == 0, f"invalid pending capture distance is rejected: {invalid}")

configure()
put(cam+0x38, "B", 1)
step(direction=(1, 0, 0))
check(status() == 0, "new capture waits for drone without consuming request in handheld mode")
put(cam+0x38, "B", 4)
step(direction=(1, 0, 0), time=1010000)
check(target() == (10, 0, 0) and status() == 1, "first valid drone frame consumes pending capture")
put(base+392, "i", 0)
output, _, _ = step(direction=(0, 0, 1), time=1020000)
check(output == (1, 0, 0) and abs(get(cam+0x120, "f")[0]-math.pi/2) < 0.000025
      and get(cam+0x124, "f")[0] == 0, "switch off hands displayed view to native yaw/pitch without a snap")
put(base+136, "i", 1)
put(base+144, "i", 1)
step(direction=(0, 0, 1), time=1030000)
output, _, _ = step(direction=(1, 0, 0), time=1040000)
check(0 < output[0] < 1 and get(base+188, "I")[0] == 1, "cinematic and breathing resume after fixed point is disabled")

configure(200)
step((1000, -1000, 500), (1, 0, 0))
check(target() == (1200, -1000, 500), "maximum distance and larger world coordinates capture accurately")
kept = target()
for frame in range(1, 240*45+1):
    step((1000, -1000, 500), (0, 0, 1), 1000000+round(frame*1000000/240))
check(target() == kept and get(nod+0x140, "fff") == (1, 0, 0), "45 seconds at 240 FPS have no target drift or stationary view jitter")
print(f"{checks} production native focus algorithm checks passed; no game process accessed")
