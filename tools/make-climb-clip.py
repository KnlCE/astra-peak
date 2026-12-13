#!/usr/bin/env python3
"""Make her climb a rock face and over its edge, on the Universal Animation Library skeleton.

    py -I tools/make-climb-clip.py [--draw climb.png] [--draw-over over.png]

No free (CC0) clip of a climb up a wall was found (2026-12-12: Quaternius UAL1/UAL2 have a vault over a
ledge, ClimbUp_1m, and no wall climb; KayKit's "Climbing" is for a character without legs). So this pack
makes its own, and dedicates them to the public domain like the rest of its clips (animpack/LICENSES.md).

Two clips, both posed by two-bone IK on the skeleton of clips/ual_hand.glb (UAL1's; UAL2 has the same):

- clips/pk_climb.glb, "Climb_Loop": up the rock, in place. Her hands and feet go to points on a wall in front
  of her (z = WALL, the same 0.3 m her brain keeps her body off the rock). Each limb holds the wall for most of
  the cycle and moves DOWN her body meanwhile at exactly SPEED, so when her brain lifts her at SPEED (the pack
  plays this clip at the rate climb_speed asks, `rate = "match"`) a hand or a foot on the rock stays where it
  is on the rock. Then it lets go and reaches up for the next hold. Right hand with left foot, left hand with
  right foot, half a cycle apart.
- clips/pk_climb_over.glb, "Climb_Over": over the edge at the top. Her hands on the edge pull her up, her
  right knee comes up onto the top, she stands up on it. The clip is in place too, and her brain moves her
  (her feet anchor) by the same two curves as the clip assumes: up by rise(u) of the height to the top and on
  by over(u) of the way onto it (MountainBrain.MantleRise/MantleOver, u = time / OVER_TIME). Every hand and
  foot on the rock is posed where the rock is once her anchor has moved that much, so it stays put on the
  rock; scaled to the real edge (her brain stretches both curves to it), as a big game's mantle warps its
  root motion to the ledge. The vault clip played while she was lifted floated her over the edge, its own
  pelvis rising a metre in the middle (2026-12-13).
"""
import json
import math
import os
import struct
import sys

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
SOURCE = os.path.join(ROOT, "animpack", "clips", "ual_hand.glb")
OUT = os.path.join(ROOT, "animpack", "clips", "pk_climb.glb")
OUT_OVER = os.path.join(ROOT, "animpack", "clips", "pk_climb_over.glb")

SPEED = 0.5      # metres a second her brain lifts her at while this plays at rate 1 (the pack's `at`)
CYCLE = 1.5      # seconds of one cycle at that speed: 0.75 m climbed per cycle (a hand moves 0.47 m)
FPS = 30
HOLD = 0.62      # share of the cycle a limb holds the rock
WALL = 0.30      # the rock's face in front of her feet anchor, metres (MountainBrain's WallGap)

# Where each limb holds: the top of its hold (y, metres over her feet anchor) and across (x; +x is her left).
HAND_TOP, HAND_X = 1.86, 0.27
FOOT_TOP, FOOT_X = 0.62, 0.16
ANKLE_OFF = 0.17  # her ankle keeps this far off the rock: the ball of the foot is on it
WRIST_OFF = 0.06  # her wrist keeps this far off it: the fingers curl onto the rock
# When each limb starts holding, as a share of the cycle.
PHASE = {"hand_r": 0.0, "foot_l": 0.08, "hand_l": 0.5, "foot_r": 0.58}

# Over the edge. Her feet anchor starts where the climb leaves it (hands on the edge, HAND_TOP over it) and
# ends standing on the top: EDGE_Y up, OVER on (from WALL off the face to OVER - WALL past the edge).
OVER_TIME = 1.6   # seconds, at rate 1 (MountainBrain.MantleTime)
EDGE_Y = 1.80     # the top's height over where her feet anchor starts, metres
OVER = 0.70       # how far on she ends from where she starts, metres
RISE_END = 0.8    # rise(u) = smooth(u / RISE_END): up, all of it by then
OVER_START = 0.4  # over(u) = smooth((u - OVER_START) / (1 - OVER_START)): on, from then


def rise(u):
    return smooth(u / RISE_END)


def over(u):
    return smooth((u - OVER_START) / (1 - OVER_START))


# ── quaternions (x, y, z, w) and vectors ─────────────────────────────────────────────────────────────
def qmul(a, b):
    ax, ay, az, aw = a
    bx, by, bz, bw = b
    return (aw * bx + ax * bw + ay * bz - az * by, aw * by - ax * bz + ay * bw + az * bx,
            aw * bz + ax * by - ay * bx + az * bw, aw * bw - ax * bx - ay * by - az * bz)


def qconj(q):
    return (-q[0], -q[1], -q[2], q[3])


def qrot(q, v):
    p = qmul(qmul(q, (v[0], v[1], v[2], 0.0)), qconj(q))
    return (p[0], p[1], p[2])


def qnorm(q):
    n = math.sqrt(sum(c * c for c in q))
    return tuple(c / n for c in q)


def qaxis(axis, angle):
    s = math.sin(angle / 2)
    a = norm(axis)
    return (a[0] * s, a[1] * s, a[2] * s, math.cos(angle / 2))


def from_to(a, b):
    """The shortest rotation taking direction a to direction b."""
    a, b = norm(a), norm(b)
    d = dot(a, b)
    if d < -0.999999:
        axis = cross((1, 0, 0), a)
        if length(axis) < 1e-6:
            axis = cross((0, 1, 0), a)
        return qaxis(axis, math.pi)
    c = cross(a, b)
    return qnorm((c[0], c[1], c[2], 1 + d))


def add(a, b):
    return (a[0] + b[0], a[1] + b[1], a[2] + b[2])


def sub(a, b):
    return (a[0] - b[0], a[1] - b[1], a[2] - b[2])


def mul(a, s):
    return (a[0] * s, a[1] * s, a[2] * s)


def dot(a, b):
    return a[0] * b[0] + a[1] * b[1] + a[2] * b[2]


def cross(a, b):
    return (a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0])


def length(a):
    return math.sqrt(dot(a, a))


def norm(a):
    n = length(a)
    return (a[0] / n, a[1] / n, a[2] / n)


def lerp(a, b, t):
    return add(a, mul(sub(b, a), t))


def smooth(t):
    t = min(1.0, max(0.0, t))
    return t * t * (3 - 2 * t)


# ── the glb ──────────────────────────────────────────────────────────────────────────────────────────
def load(path):
    raw = open(path, "rb").read()
    n = struct.unpack("<I", raw[12:16])[0]
    doc = json.loads(raw[20:20 + n])
    at = 20 + n
    size = struct.unpack("<I", raw[at:at + 4])[0]
    return doc, bytearray(raw[at + 8:at + 8 + size])


class Rig:
    def __init__(self, doc):
        self.nodes = doc["nodes"]
        self.parent = {}
        for i, n in enumerate(self.nodes):
            for c in n.get("children", []):
                self.parent[c] = i
        self.index = {n.get("name"): i for i, n in enumerate(self.nodes)}

    def rest_t(self, i):
        return tuple(self.nodes[i].get("translation", (0.0, 0.0, 0.0)))

    def rest_r(self, i):
        return tuple(self.nodes[i].get("rotation", (0.0, 0.0, 0.0, 1.0)))

    def world(self, pose, i):
        """World position and rotation of node i under pose (node → local rotation; '_t' → pelvis move)."""
        t = pose.get(("t", i), self.rest_t(i))
        r = pose.get(i, self.rest_r(i))
        if i in self.parent:
            pt, pr = self.world(pose, self.parent[i])
            return add(pt, qrot(pr, t)), qmul(pr, r)
        return t, r


class Pose:
    def __init__(self, rig):
        self.rig = rig
        self.local = {}

    def world(self, name):
        return self.rig.world(self.local, self.rig.index[name])

    def turn(self, name, delta):
        """Turn a bone by a WORLD rotation, keeping its parent where it is."""
        i = self.rig.index[name]
        _, pr = self.rig.world(self.local, self.rig.parent[i])
        r = self.local.get(i, self.rig.rest_r(i))
        self.local[i] = qnorm(qmul(qmul(qmul(qconj(pr), delta), pr), r))

    def aim(self, name, child, to):
        """Turn a bone so its child lies toward the point `to`."""
        at, _ = self.world(name)
        now, _ = self.world(child)
        self.turn(name, from_to(sub(now, at), sub(to, at)))

    def reach(self, upper, lower, end, target, pole):
        """Two-bone IK: upper and lower bent so end is at target, the joint between toward pole."""
        s, _ = self.world(upper)
        e0, _ = self.world(lower)
        t0, _ = self.world(end)
        l1, l2 = length(sub(e0, s)), length(sub(t0, e0))
        way = sub(target, s)
        d = min(max(length(way), abs(l1 - l2) + 1e-4), l1 + l2 - 1e-4)
        u = norm(way)
        a = (l1 * l1 - l2 * l2 + d * d) / (2 * d)
        h = math.sqrt(max(0.0, l1 * l1 - a * a))
        p = sub(pole, mul(u, dot(pole, u)))
        p = norm(p) if length(p) > 1e-6 else norm(cross(u, (1, 0, 0)))
        joint = add(add(s, mul(u, a)), mul(p, h))
        self.aim(upper, lower, joint)
        self.aim(lower, end, add(s, mul(u, d)))


# ── the climb ───────────────────────────────────────────────────────────────────────────────────────
def limb(top, phase, t):
    """Where one limb is at time t: (height, off the rock 0..1). Holding, it moves down at SPEED; then it
    lets go, comes off the rock and reaches up to the next hold."""
    hold = HOLD * CYCLE
    drop = SPEED * hold
    u = ((t / CYCLE) - phase) % 1.0 * CYCLE
    if u < hold:
        return top - SPEED * u, 0.0
    s = (u - hold) / (CYCLE - hold)
    return top - drop + drop * smooth(s), math.sin(math.pi * s)


def frame(rig, t):
    pose = Pose(rig)
    phase = (t / CYCLE) % 1.0
    # Her hips close to the rock, low, swaying a little toward the arm that pulls; her back leaning in.
    pelvis = rig.index["pelvis"]
    rest = rig.rest_t(pelvis)
    sway = 0.035 * math.sin(2 * math.pi * phase)
    pose.local[("t", pelvis)] = rest  # set below in world terms
    pw, _ = pose.world("pelvis")
    want = (sway, 0.86 + 0.015 * math.cos(4 * math.pi * phase), 0.02)
    # the pelvis's parent is the root (turned Z-up to Y-up): move it there in the root's own frame
    _, rr = rig.world({}, rig.parent[pelvis])
    pose.local[("t", pelvis)] = add(rest, qrot(qconj(rr), sub(want, pw)))
    pose.turn("pelvis", qaxis((0, 0, 1), -0.06 * math.sin(2 * math.pi * phase)))
    pose.turn("spine_01", qaxis((1, 0, 0), 0.10))
    pose.turn("spine_02", qaxis((1, 0, 0), 0.06))
    pose.turn("spine_03", qaxis((0, 1, 0), 0.08 * math.sin(2 * math.pi * phase)))
    # Her head up, toward the next hold.
    pose.turn("neck_01", qaxis((1, 0, 0), -0.25))
    pose.turn("Head", qaxis((1, 0, 0), -0.15))
    # Shoulders up a little with the arm that reaches.
    for side, sign in (("l", 1), ("r", -1)):
        y, off = limb(HAND_TOP, PHASE["hand_" + side], t)
        lift = smooth((y - 1.45) / 0.4) * 0.18
        pose.turn("clavicle_" + side, qaxis((0, 0, 1), sign * lift))
    targets = {}
    for side, sign in (("l", 1), ("r", -1)):
        y, off = limb(HAND_TOP, PHASE["hand_" + side], t)
        hand = (sign * HAND_X, y, WALL - WRIST_OFF - 0.13 * off)
        targets["hand_" + side] = hand
        pose.reach("upperarm_" + side, "lowerarm_" + side, "hand_" + side, hand, (sign * 0.6, -1.0, -0.4))
        # the palm on the rock, fingers up: the fingers turned up, then the hand twisted about them until the palm
        # faces the rock (the palm's normal is -cross(index, pinky) on the left hand, +cross on the right)
        hw, _ = pose.world("hand_" + side)
        mid, _ = pose.world("middle_01_" + side)
        pose.turn("hand_" + side, from_to(sub(mid, hw), (sign * 0.15, 1.0, 0.25)))
        hw, _ = pose.world("hand_" + side)
        mid, _ = pose.world("middle_01_" + side)
        index, _ = pose.world("index_01_" + side)
        pinky, _ = pose.world("pinky_01_" + side)
        along = norm(sub(mid, hw))
        palm = mul(cross(sub(index, hw), sub(pinky, hw)), -sign)
        want = (0.0, -0.2 * off, 1.0)  # coming off the rock, the palm turns down a little
        palm = sub(palm, mul(along, dot(palm, along)))
        want = sub(want, mul(along, dot(want, along)))
        if length(palm) > 1e-6 and length(want) > 1e-6:
            pose.turn("hand_" + side, from_to(palm, want))
        # fingers curled over the hold, opened while the hand reaches for the next
        grip = 1.0 - off
        axis = cross(along, norm(want))
        if length(axis) > 1e-6:
            for finger in ("index", "middle", "ring", "pinky"):
                for joint, angle in (("01", 0.25), ("02", 0.5), ("03", 0.35)):
                    pose.turn(f"{finger}_{joint}_{side}", qaxis(axis, angle * grip))
        y, off = limb(FOOT_TOP, PHASE["foot_" + side], t)
        foot = (sign * FOOT_X, y + 0.05 * off, WALL - ANKLE_OFF - 0.12 * off)
        targets["foot_" + side] = foot
        pose.reach("thigh_" + side, "calf_" + side, "foot_" + side, foot, (sign * 1.0, 0.15, 0.3))
        # the ball of the foot toward the rock (knees out to the sides, as a climber's: not into the rock)
        fw, _ = pose.world("foot_" + side)
        ball, _ = pose.world("ball_" + side)
        pose.turn("foot_" + side, from_to(sub(ball, fw), (0.0, -0.35, 1.0)))
    return pose, targets


# ── over the edge ───────────────────────────────────────────────────────────────────────────────────
def bezier(a, c, b, k):
    """A point on the curve from a to b bent toward c (quadratic)."""
    return add(add(mul(a, (1 - k) ** 2), mul(c, 2 * k * (1 - k))), mul(b, k * k))


def span(u, a, b):
    """0 before a, 1 after b, eased between."""
    return smooth((u - a) / (b - a))


def bump(u, a, b):
    """0 outside a..b, up to 1 in its middle."""
    return math.sin(math.pi * min(1.0, max(0.0, (u - a) / (b - a))))


class Rest:
    """The skeleton standing: where its pelvis and feet are, and which way the balls of the feet point."""

    def __init__(self, rig):
        pose = Pose(rig)
        self.pelvis, _ = pose.world("pelvis")
        self.foot, self.ball = {}, {}
        for side in "lr":
            f, _ = pose.world("foot_" + side)
            b, _ = pose.world("ball_" + side)
            self.foot[side] = f
            self.ball[side] = norm(sub(b, f))


def pelvis_at(rest, u):
    """Her pelvis over the edge at u, in the edge's frame: as on the rock at first, low while her knee comes up
    (and forward over the top), standing as the skeleton stands at the end."""
    stand = span(u, 0.6, 1.0)
    crouch = 0.30 * bump(u, 0.35, 0.85)
    lean = bump(u, 0.38, 0.83)
    root = (0.0, EDGE_Y * rise(u), OVER * over(u))
    return add(root, (0.0, 0.86 + (rest.pelvis[1] - 0.86) * stand - crouch,
                      0.02 + (rest.pelvis[2] - 0.02) * stand + 0.10 * lean))


def over_frame(rig, rest, u):
    """Over the edge at u (0..1 of OVER_TIME). Everything of the rock is in the edge's frame: her feet anchor
    starts at the origin, the rock's face is at z = WALL below EDGE_Y, its top at y = EDGE_Y beyond it. Posed in
    her anchor's frame, which has moved up by rise(u) and on by over(u) of the way."""
    pose = Pose(rig)
    root = (0.0, EDGE_Y * rise(u), OVER * over(u))

    def here(p):
        return sub(p, root)

    stand = span(u, 0.6, 1.0)
    lean = bump(u, 0.38, 0.83)
    pelvis_w = pelvis_at(rest, u)
    pelvis = rig.index["pelvis"]
    base = rig.rest_t(pelvis)
    pose.local[("t", pelvis)] = base
    pw, _ = pose.world("pelvis")
    _, rr = rig.world({}, rig.parent[pelvis])
    pose.local[("t", pelvis)] = add(base, qrot(qconj(rr), sub(here(pelvis_w), pw)))
    pose.turn("spine_01", qaxis((1, 0, 0), 0.10 * (1 - stand) + 0.30 * lean))
    pose.turn("spine_02", qaxis((1, 0, 0), 0.06 * (1 - stand) + 0.25 * lean))
    # Looking up at the edge, then over it, then ahead.
    up_look = 1 - span(u, 0.3, 0.6)
    pose.turn("neck_01", qaxis((1, 0, 0), -0.25 * up_look + 0.15 * lean))
    pose.turn("Head", qaxis((1, 0, 0), -0.15 * up_look))
    targets = {}
    hip, _ = pose.world("pelvis")
    let_go = span(u, 0.50, 0.78)       # her hands push off the top for her sides, the knee up on it
    for side, sign in (("l", 1), ("r", -1)):
        pose.turn("clavicle_" + side, qaxis((0, 0, 1), sign * 0.12 * (1 - let_go)))
        hold = here((sign * HAND_X, EDGE_Y + 0.03, WALL + 0.06))
        at_side = add(hip, (sign * 0.21, -0.02, 0.02))
        hand = add(lerp(hold, at_side, let_go), (0.0, 0.12 * bump(let_go, 0, 1), -0.05 * bump(let_go, 0, 1)))
        if let_go < 0.05:
            targets["hand_" + side] = hand  # checked while it holds the top; pushing off, it only swings
        pose.reach("upperarm_" + side, "lowerarm_" + side, "hand_" + side, hand,
                   lerp((sign * 0.6, -0.3, -1.0), (sign * 0.2, 0.0, -1.0), let_go))
        fingers = norm(lerp((sign * 0.2, 0.0, 1.0), (0.0, -1.0, 0.1), let_go))
        palm_want = norm(lerp((0.0, -1.0, 0.0), (-sign, 0.0, 0.0), let_go))
        hw, _ = pose.world("hand_" + side)
        mid, _ = pose.world("middle_01_" + side)
        pose.turn("hand_" + side, from_to(sub(mid, hw), fingers))
        hw, _ = pose.world("hand_" + side)
        mid, _ = pose.world("middle_01_" + side)
        index, _ = pose.world("index_01_" + side)
        pinky, _ = pose.world("pinky_01_" + side)
        along = norm(sub(mid, hw))
        palm = mul(cross(sub(index, hw), sub(pinky, hw)), -sign)
        palm = sub(palm, mul(along, dot(palm, along)))
        want = sub(palm_want, mul(along, dot(palm_want, along)))
        if length(palm) > 1e-6 and length(want) > 1e-6:
            pose.turn("hand_" + side, from_to(palm, want))
        grip = 0.6 * (1 - let_go) + 0.25 * let_go
        axis = cross(along, norm(want)) if length(want) > 1e-6 else (1, 0, 0)
        if length(axis) > 1e-6:
            for finger in ("index", "middle", "ring", "pinky"):
                for joint, angle in (("01", 0.25), ("02", 0.5), ("03", 0.35)):
                    pose.turn(f"{finger}_{joint}_{side}", qaxis(axis, angle * grip))
    # Her feet: where they end, standing on the top (the skeleton's own stance).
    final = {s: add((0.0, EDGE_Y, OVER), rest.foot[s]) for s in "lr"}
    # Right foot: on its hold, a step up the face, then the knee up and the foot onto the top, where it stays.
    low_r = (-FOOT_X, FOOT_TOP - 0.25, WALL - ANKLE_OFF)
    high_r = (-FOOT_X, 1.15, WALL - ANKLE_OFF)
    if u < 0.26:
        k = span(u, 0.12, 0.26)
        foot_r = add(lerp(low_r, high_r, k), (0.0, 0.0, -0.12 * bump(k, 0, 1)))
    elif u < 0.42:
        foot_r = high_r
    else:
        foot_r = bezier(high_r, (-0.14, EDGE_Y + 0.40, WALL - 0.20), final["r"], span(u, 0.42, 0.58))
    # Left foot: on its hold while the arms pull, hanging below her hip (off the face), then up and over the lip.
    wall_l = (FOOT_X, FOOT_TOP, WALL - ANKLE_OFF)

    def hang_l(v):
        p = pelvis_at(rest, v)
        return (0.12, p[1] - 0.74, min(p[2], WALL - 0.12))

    if u < 0.38:
        foot_l = lerp(wall_l, hang_l(u), span(u, 0.28, 0.38))
    elif u < 0.62:
        foot_l = hang_l(u)
    else:
        foot_l = bezier(hang_l(0.62), (0.12, EDGE_Y + 0.45, WALL - 0.20), final["l"], span(u, 0.62, 0.92))
    on_wall = {"r": 1 - span(u, 0.40, 0.48), "l": 1 - span(u, 0.30, 0.40)}
    on_top = {"r": span(u, 0.50, 0.58), "l": span(u, 0.85, 0.92)}
    for side, sign, w in (("l", 1, foot_l), ("r", -1, foot_r)):
        target = here(w)
        targets["foot_" + side] = target
        knee_up = (sign * 0.3, 0.6, 1.0)
        pole = lerp(lerp(knee_up, (sign * 1.0, 0.15, 0.3), on_wall[side]), (sign * 0.1, 0.0, 1.0), stand)
        pose.reach("thigh_" + side, "calf_" + side, "foot_" + side, target, pole)
        fw, _ = pose.world("foot_" + side)
        ball, _ = pose.world("ball_" + side)
        toward = norm(lerp(lerp((0.0, -0.6, 0.8), (0.0, -0.35, 1.0), on_wall[side]), rest.ball[side], on_top[side]))
        pose.turn("foot_" + side, from_to(sub(ball, fw), toward))
    return pose, targets, root


ANIMATED = ["pelvis", "spine_01", "spine_02", "spine_03", "neck_01", "Head",
            "clavicle_l", "upperarm_l", "lowerarm_l", "hand_l", "clavicle_r", "upperarm_r", "lowerarm_r", "hand_r",
            "thigh_l", "calf_l", "foot_l", "thigh_r", "calf_r", "foot_r"] + [
            f"{finger}_{joint}_{side}" for side in "lr" for finger in ("index", "middle", "ring", "pinky")
            for joint in ("01", "02", "03")]


def write(doc, blob, rig, frames, clip):
    def pad(b):
        while len(b) % 4:
            b.append(0)

    doc = json.loads(json.dumps(doc))
    pad(blob)

    def accessor(values, kind):
        pad(blob)
        start = len(blob)
        width = {"SCALAR": 1, "VEC3": 3, "VEC4": 4}[kind]
        for v in values:
            blob.extend(struct.pack("<%df" % width, *(v if width > 1 else (v,))))
        doc["bufferViews"].append({"buffer": 0, "byteOffset": start, "byteLength": len(blob) - start})
        acc = {"bufferView": len(doc["bufferViews"]) - 1, "componentType": 5126, "count": len(values), "type": kind}
        if kind == "SCALAR":
            acc["min"], acc["max"] = [min(values)], [max(values)]
        doc["accessors"].append(acc)
        return len(doc["accessors"]) - 1

    times = [k / FPS for k in range(len(frames))]
    time_acc = accessor(times, "SCALAR")
    samplers, channels = [], []
    for name in ANIMATED:
        i = rig.index[name]
        rot = [f.local.get(i, rig.rest_r(i)) for f in frames]
        # one hemisphere from frame to frame, so the linear sampler never takes the long way round
        for k in range(1, len(rot)):
            if sum(a * b for a, b in zip(rot[k - 1], rot[k])) < 0:
                rot[k] = tuple(-c for c in rot[k])
        samplers.append({"input": time_acc, "output": accessor(rot, "VEC4"), "interpolation": "LINEAR"})
        channels.append({"sampler": len(samplers) - 1, "target": {"node": i, "path": "rotation"}})
    pelvis = rig.index["pelvis"]
    move = [f.local.get(("t", pelvis), rig.rest_t(pelvis)) for f in frames]
    samplers.append({"input": time_acc, "output": accessor(move, "VEC3"), "interpolation": "LINEAR"})
    channels.append({"sampler": len(samplers) - 1, "target": {"node": pelvis, "path": "translation"}})
    doc["animations"] = [{"name": clip, "samplers": samplers, "channels": channels}]
    doc["buffers"] = [{"byteLength": len(blob)}]
    text = json.dumps(doc, separators=(",", ":")).encode("utf-8")
    while len(text) % 4:
        text += b" "
    out = bytearray()
    out += struct.pack("<III", 0x46546C67, 2, 12 + 8 + len(text) + 8 + len(blob))
    out += struct.pack("<II", len(text), 0x4E4F534A) + text
    out += struct.pack("<II", len(blob), 0x004E4942) + blob
    return bytes(out)


def main():
    doc, blob = load(SOURCE)
    # keep the skin's own data, drop the vault's animation data: only what the skin and mesh use stays
    used = set()
    for s in doc.get("skins", []):
        if "inverseBindMatrices" in s:
            used.add(s["inverseBindMatrices"])
    for m in doc.get("meshes", []):
        for p in m["primitives"]:
            used.update(p["attributes"].values())
            if "indices" in p:
                used.add(p["indices"])
    rig = Rig(doc)
    count = int(round(CYCLE * FPS))
    frames, worst = [], 0.0
    for k in range(count + 1):
        pose, targets = frame(rig, (k % count) / FPS)
        for name, want in targets.items():
            got, _ = pose.world(name)
            worst = max(worst, length(sub(got, want)))
        frames.append(pose)
    if worst > 0.03:
        print(f"make-climb-clip: a hand or a foot is {worst:.3f} m off its hold (out of reach)")
    keep_acc, keep_view = sorted(used), sorted({doc["accessors"][a]["bufferView"] for a in used})
    new_blob = bytearray()
    views = []
    remap_view = {}
    for v in keep_view:
        bv = dict(doc["bufferViews"][v])
        data = blob[bv.get("byteOffset", 0):bv.get("byteOffset", 0) + bv["byteLength"]]
        while len(new_blob) % 4:
            new_blob.append(0)
        bv["byteOffset"] = len(new_blob)
        new_blob.extend(data)
        remap_view[v] = len(views)
        views.append(bv)
    accessors, remap_acc = [], {}
    for a in keep_acc:
        acc = dict(doc["accessors"][a])
        acc["bufferView"] = remap_view[acc["bufferView"]]
        remap_acc[a] = len(accessors)
        accessors.append(acc)
    for s in doc.get("skins", []):
        if "inverseBindMatrices" in s:
            s["inverseBindMatrices"] = remap_acc[s["inverseBindMatrices"]]
    for m in doc.get("meshes", []):
        for p in m["primitives"]:
            p["attributes"] = {k: remap_acc[v] for k, v in p["attributes"].items()}
            if "indices" in p:
                p["indices"] = remap_acc[p["indices"]]
    doc["bufferViews"], doc["accessors"] = views, accessors
    data = write(doc, bytearray(new_blob), rig, frames, "Climb_Loop")
    open(OUT, "wb").write(data)
    print(f"make-climb-clip: {os.path.relpath(OUT, ROOT)}: Climb_Loop, {len(frames)} frames, {CYCLE} s, "
          f"{SPEED} m/s ({SPEED * CYCLE:.2f} m a cycle), worst reach {worst * 100:.1f} cm, {len(data)} bytes")
    if "--draw" in sys.argv:
        draw(rig, frames, sys.argv[sys.argv.index("--draw") + 1])
    # Over the edge: not a loop, its last frame is its own.
    rest = Rest(rig)
    count = int(round(OVER_TIME * FPS))
    over_frames, roots, worst = [], [], 0.0
    for k in range(count + 1):
        pose, targets, root = over_frame(rig, rest, k / count)
        for name, want in targets.items():
            got, _ = pose.world(name)
            worst = max(worst, length(sub(got, want)))
        over_frames.append(pose)
        roots.append(root)
    if worst > 0.04:  # a hand lifts a few centimetres off the top as it pushes off
        print(f"make-climb-clip: over the edge, a hand or a foot is {worst:.3f} m off where it goes (out of reach)")
    data = write(doc, bytearray(new_blob), rig, over_frames, "Climb_Over")
    open(OUT_OVER, "wb").write(data)
    print(f"make-climb-clip: {os.path.relpath(OUT_OVER, ROOT)}: Climb_Over, {len(over_frames)} frames, {OVER_TIME} s, "
          f"{EDGE_Y} m up and {OVER} m on, worst reach {worst * 100:.1f} cm, {len(data)} bytes")
    if "--draw-over" in sys.argv:
        draw_over(rig, over_frames, roots, sys.argv[sys.argv.index("--draw-over") + 1])


BONES = [("pelvis", "spine_01"), ("spine_01", "spine_02"), ("spine_02", "spine_03"), ("spine_03", "neck_01"),
         ("neck_01", "Head"), ("spine_03", "clavicle_l"), ("clavicle_l", "upperarm_l"), ("upperarm_l", "lowerarm_l"),
         ("lowerarm_l", "hand_l"), ("hand_l", "middle_01_l"), ("spine_03", "clavicle_r"), ("clavicle_r", "upperarm_r"),
         ("upperarm_r", "lowerarm_r"), ("lowerarm_r", "hand_r"), ("hand_r", "middle_01_r"), ("pelvis", "thigh_l"),
         ("thigh_l", "calf_l"), ("calf_l", "foot_l"), ("foot_l", "ball_l"), ("pelvis", "thigh_r"), ("thigh_r", "calf_r"),
         ("calf_r", "foot_r"), ("foot_r", "ball_r")]


def draw(rig, frames, path):
    """Stick figures of every third frame, from the front and from the side (the rock on the right)."""
    from PIL import Image, ImageDraw
    pick = frames[::3]
    w, h = 200, 240
    img = Image.new("RGB", (w * 2 * 4, h * ((len(pick) + 3) // 4)), "white")
    d = ImageDraw.Draw(img)
    for n, pose in enumerate(pick):
        ox, oy = (n % 4) * w * 2, (n // 4) * h
        for view in (0, 1):
            bx = ox + view * w
            d.rectangle([bx, oy, bx + w - 1, oy + h - 1], outline="#ccc")
            if view:
                d.line([bx + w / 2 + WALL * 100, oy, bx + w / 2 + WALL * 100, oy + h], fill="#bbb", width=2)
            for a, b in BONES:
                pa, _ = pose.world(a)
                pb, _ = pose.world(b)
                ha, hb = (pa[0], pb[0]) if view == 0 else (pa[2], pb[2])
                col = "red" if a.endswith("_l") or b.endswith("_l") else "blue" if a.endswith("_r") or b.endswith("_r") else "black"
                d.line([bx + w / 2 + ha * 100, oy + h - 20 - pa[1] * 100, bx + w / 2 + hb * 100, oy + h - 20 - pb[1] * 100], fill=col, width=3)
            d.text((bx + 4, oy + 4), f"{n * 3}/{len(frames) - 1} {'front' if view == 0 else 'side'}", fill="black")
    img.save(path)


def draw_over(rig, frames, roots, path):
    """Every third frame over the edge, from the side, where the rock is (grey): her anchor moved by the curves."""
    from PIL import Image, ImageDraw
    pick = list(range(0, len(frames), 3))
    if pick[-1] != len(frames) - 1:
        pick.append(len(frames) - 1)
    w, h, s = 220, 340, 100
    cols = 6
    img = Image.new("RGB", (w * cols, h * ((len(pick) + cols - 1) // cols)), "white")
    d = ImageDraw.Draw(img)
    for n, k in enumerate(pick):
        ox, oy = (n % cols) * w, (n // cols) * h
        d.rectangle([ox, oy, ox + w - 1, oy + h - 1], outline="#ccc")

        def at(p):
            return ox + 60 + p[2] * s, oy + h - 20 - p[1] * s

        d.polygon([at((0, -1, WALL)), at((0, EDGE_Y, WALL)), at((0, EDGE_Y, 1.4)), at((0, -1, 1.4))], fill="#ddd")
        root = roots[k]
        for a, b in BONES:
            pa, _ = frames[k].world(a)
            pb, _ = frames[k].world(b)
            col = "red" if a.endswith("_l") or b.endswith("_l") else "blue" if a.endswith("_r") or b.endswith("_r") else "black"
            d.line([at(add(pa, root)), at(add(pb, root))], fill=col, width=3)
        d.text((ox + 4, oy + 4), f"{k}/{len(frames) - 1}", fill="black")
    img.save(path)


if __name__ == "__main__":
    main()
