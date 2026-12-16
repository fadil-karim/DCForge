# -*- coding: utf-8 -*-
# Golden values for the C# port of pymep_bridge. Run under IronPython 2.7
# (the runtime pyMEP ships on): writes one JSON document - the inputs and
# what pymep_bridge makes of them - to the path given as the first argument.
from __future__ import print_function
import sys, json, math, random
LIB = "/home/user/pyMEP/pyMEP.extension/lib"
if LIB not in sys.path:
    sys.path.insert(0, LIB)
import pymep_bridge as BR

random.seed(20261216)


def r(a, b, nd=None):
    v = random.uniform(a, b)
    return round(v, nd) if nd is not None else v


def plain(v):
    """tuples -> lists, recursively, for JSON."""
    if isinstance(v, dict):
        return dict((k, plain(x)) for k, x in v.items())
    if isinstance(v, (list, tuple)):
        return [plain(x) for x in v]
    return v


def attempt(fn):
    try:
        return {"ok": plain(fn())}
    except ValueError as ex:
        return {"error": u"{0}".format(ex)}


def mk_posts(sx, sy, ang, span, width, z0, z1, h, size, jitter, sections, skew):
    ux, uy = math.cos(ang), math.sin(ang)
    vx, vy = -uy, ux
    ex, ey = sx + ux * span, sy + uy * span
    out = []
    for (cx, cy, zb) in ((sx, sy, z0), (ex, ey, z1)):
        pair = []
        for side in (1, -1):
            t = side * width / 2.0 + (r(-jitter, jitter) if jitter else 0.0)
            along = r(-skew, skew) if skew else 0.0
            x = cx + vx * t + ux * along
            y = cy + vy * t + uy * along
            zbp = zb + (r(-0.002, 0.002) if jitter else 0.0)
            p = {"x": x, "y": y, "z_bottom": zbp, "z_top": zbp + h + (r(-0.01, 0.01) if jitter else 0.0),
                 "size_m": size}
            if sections:
                a, b = sections
                off = r(-0.02, 0.02) if jitter else 0.0
                # a rectangle a along the span, b across, turned with the bridge
                pts = []
                for (da, db) in ((-a / 2, -b / 2), (a / 2, -b / 2), (a / 2, b / 2), (-a / 2, b / 2)):
                    pts.append([x + ux * (da + off) + vx * db, y + uy * (da + off) + vy * db])
                p["section"] = pts
            pair.append(p)
        if random.random() < 0.5:
            pair.reverse()
        out.append(pair)
    return out[0], out[1]


TRUSS = [k for k, _l in BR.TRUSSES]
BRACE = [k for k, _l in BR.BRACINGS]
ENDS = [k for k, _l in BR.CHORD_ENDS]


def random_design(i):
    d = {"truss": TRUSS[i % len(TRUSS)], "bracing": BRACE[(i * 2 + i // 6) % len(BRACE)]}
    mode = ("length", "count", "angle")[i % 3]
    d["panel_mode"] = mode
    if mode == "length":
        d["panel_length_m"] = r(1.5, 3.5, 3)
    elif mode == "count":
        d["panels"] = random.choice([3, 4, 5, 6, 7, "8", 9.4])
    else:
        d["brace_angle_deg"] = r(35.0, 70.0, 1)
    if random.random() < 0.5:
        d["height_m"] = r(1.2, 2.6, 3)
    if random.random() < 0.4:
        d["bottom_chord_offset_m"] = r(-0.2, 0.1, 3)
    d["floor_thickness_m"] = random.choice([0.006, 0.15, 0.2])
    d["crossbeam_depth_m"] = random.choice([0.0, 0.15, 0.203])
    d["bottom_chord_depth_m"] = random.choice([0.0, 0.1, 0.152])
    d["deck_top_offset_m"] = random.choice([0.0, 0.05, -0.03])
    d["top_chord_end"] = random.choice(ENDS)
    d["bottom_chord_end"] = random.choice(ENDS)
    d["top_chord_cutback_m"] = random.choice([0.0, 0.01, 0.025])
    d["bottom_chord_cutback_m"] = random.choice([0.0, 0.01, 0.02])
    if random.random() < 0.25:
        d["chord_extension_m"] = random.choice([0.0, 0.05, -0.1, 0.1])
    if random.random() < 0.3:
        d["top_chord_pieces"] = random.choice([[6.0, None], [4.5, None, 3.25], [None, 5.0], [3.0, 3.0]])
    elif random.random() < 0.4:
        d["top_chord_split_m"] = r(4.0, 9.0, 2)
    if random.random() < 0.3:
        d["bottom_chord_pieces"] = random.choice([[None, 4.0, 4.0], [5.5, None], [2.0, None, 2.0, 2.0]])
    elif random.random() < 0.4:
        d["bottom_chord_split_m"] = r(4.0, 9.0, 2)
    d["brace_end_offset_m"] = random.choice([0.0, 0.15, 0.25])
    d["end_posts"] = random.random() < 0.25
    if random.random() < 0.3:
        d["deck_end_m"] = random.choice([0.0, -0.05, 0.2])
    d["deck_clearance_m"] = random.choice([0.0, 0.01, 0.02])
    if random.random() < 0.4:
        d["plan_bays"] = random.choice([3, 5, 6, 7])
    d["brace_bays"] = random.choice([1, 2, 3])
    d["split_x"] = random.random() < 0.6
    d["brace_mirror_span"] = random.random() < 0.3
    d["brace_mirror_across"] = random.random() < 0.3
    if random.random() < 0.5:
        d["stiffener_mode"] = "count"
        d["stiffeners_across"] = random.choice([0, 1, 2])
    else:
        d["stiffener_spacing_m"] = random.choice([0.0, 0.45, 0.5, 0.7])
    d["stringers_across"] = random.choice([0, 0, 1, 2])
    d["stiffener_gap_m"] = random.choice([0.0, 0.05, 0.1])
    if random.random() < 0.6:
        d["types"] = {"railing": random.choice(["77", "none", ""]), "top_chord": "12"}
        d["railing_inset_m"] = random.choice([0.05, 0.1])
        if random.random() < 0.4:
            d["railing_width_m"] = r(1.5, 2.8, 2)
    if random.random() < 0.3:
        d["level_start_m"] = r(3.0, 6.0, 3)
    if random.random() < 0.3:
        d["level_end_m"] = r(3.0, 6.0, 3)
    return d


def member_out(m):
    # role, side and i are the parts of the key
    assert m["key"] == u"{0}:{1}:{2}:{3}".format(m["role"], m["side"], m["i"], m["key"].split(":")[3])
    known = set(("key", "role", "side", "i", "p1", "p2", "stype", "zjust", "free_ends", "end_cuts", "type_role"))
    assert not (set(m) - known), m
    return plain([m["key"], m["p1"], m["p2"], m["stype"], m["zjust"], m.get("free_ends"), m.get("end_cuts"),
                  m.get("type_role")])


def case(i):
    span = r(8.0, 18.0)
    sections = None
    if i % 4 == 1:
        sections = (r(0.15, 0.35, 3), r(0.12, 0.3, 3))
    s, e = mk_posts(r(-500.0, 500.0), r(-500.0, 500.0), r(-math.pi, math.pi), span,
                    r(2.0, 4.5), r(0.0, 8.0), r(0.0, 8.0), r(1.2, 2.8), random.choice([0.15, 0.2, 0.254]),
                    0.01 if i % 3 == 0 else 0.0, sections, 0.03 if i % 5 == 2 else 0.0)
    raw = random_design(i)
    shared = random.choice([0.0, 0.0, 2.5, -1.25])
    out = {"start": s, "end": e, "design": raw, "shared": shared}
    norm = attempt(lambda: BR.normalize_design(raw))
    out["norm"] = norm
    fr = attempt(lambda: BR.frame_from_posts(s, e))
    out["frame"] = fr
    if "ok" not in norm or "ok" not in fr:
        return out
    d = BR.normalize_design(raw)
    f = BR.frame_from_posts(s, e)
    out["layout"] = attempt(lambda: BR.layout(d, f))
    out["members"] = attempt(lambda: [member_out(m) for m in BR.members(d, f)])
    out["summary"] = attempt(lambda: BR.summary(d, f))
    out["eff"] = attempt(lambda: BR.effective_frame(d, f, shared))
    if i % 2 == 0:
        out["world"] = attempt(lambda: [[m["key"], m["p1"], m["p2"], m.get("roll"), m.get("up")] for m in BR.world_members(d, f, shared)])
    out["deck"] = attempt(lambda: BR.world_deck(d, f, shared))
    out["extras"] = attempt(lambda: {
        "stiff": BR.stiffener_positions(d, f), "rails": BR.railing_positions(d, f),
        "deck_extent": BR.deck_extent(d, f), "profile": BR.deck_profile(d, f),
        "chord_top": BR.chord_extent(d, f, "top_chord"), "chord_bottom": BR.chord_extent(d, f, "bottom_chord"),
        "chord_other": BR.chord_extent(d, f, "diagonal"),
        "into": BR.chord_into_posts(d, f), "angle": BR.brace_angle(d, f), "height": BR.height(d, f),
        "truss_height": BR.truss_height(d, f), "bcl": BR.bottom_chord_level(d), "half_t": BR.post_half_t(f),
        "base_z": BR.base_z(f, 3.7), "to_world": BR.to_world(f, 3.7, -0.4, 1.1),
        "cuts": [[m["key"], BR.cut_points(m)] for m in BR.members(d, f) if m.get("end_cuts")]})
    out["record_frame"] = attempt(lambda: BR.frame_from_record(json.loads(json.dumps(
        BR.record(u"B", d, {}, f, {u"k": 1}, 7, u"now")))))
    return out


def motions(cases):
    """rigid_motion / frame_changed / deck_motion between a frame and a moved,
    turned or reshaped copy of its posts."""
    res = []
    for i in range(10):
        span = r(10.0, 25.0)
        ang = r(-math.pi, math.pi)
        args = [r(-100.0, 100.0), r(-100.0, 100.0), ang, span, r(2.5, 4.0), r(0.0, 5.0), r(0.0, 5.0),
                r(1.5, 2.5), 0.2, 0.0, None, 0.0]
        s, e = mk_posts(*args)
        kind = i % 5
        b = list(args)
        if kind == 0:
            b[0] += r(-5.0, 5.0)
            b[1] += r(-5.0, 5.0)
            b[5] += 0.4
            b[6] += 0.4
        elif kind == 1:
            b[2] = ang + r(-3.0, 3.0)
        elif kind == 2:
            b[3] = span + 0.5
        elif kind == 3:
            b[7] += 0.3
        else:
            b[6] += 0.2
        random.seed(1000 + i)          # the same post shuffle for the copy
        s2, e2 = mk_posts(*b)
        fa, fb = BR.frame_from_posts(s, e), BR.frame_from_posts(s2, e2)
        d = BR.normalize_design({"panel_mode": "count", "panels": 5})
        res.append({"a": [s, e], "b": [s2, e2],
                    "rigid": plain(BR.rigid_motion(fa, fb)), "changed": BR.frame_changed(fa, fb),
                    "deck": plain(BR.deck_motion(BR.world_deck(d, fa), BR.world_deck(d, fb)))})
    return res


def resizes():
    res = []
    for i in range(30):
        n = random.choice([2, 3, 4, 5])
        lst = [r(0.3, 6.0, 3) for _k in range(n)]
        lst[random.randrange(n)] = None
        total = sum(x for x in lst if x is not None) + r(0.5, 8.0, 3)
        new = r(0.2, 12.0, 3)
        res.append({"pieces": lst, "total": total, "new": new,
                    "out": attempt(lambda: BR.resize_variable(lst, total, new))})
    for i in range(15):
        s0, s1 = r(-1.0, 1.0), r(8.0, 30.0)
        mx = random.choice([0.0, r(2.0, 12.0, 2), 50.0])
        pl = random.choice([[], [6.0, None], [None, 5.5, 4.0], [r(1.0, 5.0, 3), None, r(1.0, 5.0, 3)],
                            [20.0, None]])
        res.append({"s0": s0, "s1": s1, "max": mx, "pl": pl,
                    "spans": attempt(lambda: BR.piece_spans(s0, s1, pl, mx, u"top chord")),
                    "pieces": attempt(lambda: BR.pieces(s0, s1, mx))})
    return res


BAD = [{"truss": "bowstring"}, {"bracing": "k"}, {"top_chord_end": "middle"}, {"stiffener_mode": "x"},
       {"panel_length_m": "abc"}, {"height_m": "tall"}, {"panels": "many"}, {"plan_bays": "lots"},
       {"panel_mode": "random"}, {"brace_angle_deg": "steep"}, {"brace_angle_deg": 4.99},
       {"panel_length_m": 0}, {"panels": 0}, {"height_m": -1}, {"floor_thickness_m": -0.1},
       {"deck_clearance_m": -0.1}, {"top_chord_split_m": -1}, {"stiffener_spacing_m": -0.5},
       {"brace_end_offset_m": -0.01}, {"top_chord_cutback_m": -0.01}, {"railing_width_m": 0},
       {"top_chord_pieces": [None, None]}, {"bottom_chord_pieces": [3.0, -1.0]},
       {"top_chord_pieces": ["x", 2.0]}, {"top_chord_pieces": 5},
       {"panels": "4.6", "plan_bays": 0, "brace_bays": -3, "stiffeners_across": -1, "stringers_across": 2.5,
        "split_x": 0, "end_posts": "yes", "types": None, "top_chord_pieces": "", "level": "301"},
       {"height_m": None, "deck_end_m": "0.25", "railing_width_m": "1.8", "panel_length_m": True},
       {"plan_bays": 2.5, "panels": 3.5, "brace_bays": "2"},
       {"top_chord_pieces": [1, "2.5", "", None]}]


def main(path):
    cases = [case(i) for i in range(12)]
    data = {"cases": cases, "motions": motions(cases), "pieces": resizes(),
            "norm": [{"in": b, "out": attempt(lambda: BR.normalize_design(b))} for b in BAD]}
    with open(path, "w") as f:
        f.write(json.dumps(data, sort_keys=True, separators=(",", ":")))


main("/tmp/claude-0/s/857528502176/scratchpad/bridge_gold/golden.json")
