from app.packing import eligible, timeline


def require(condition):
    if not condition:
        raise ValueError("独立复核失败，禁止确认")


def validate(o, result):
    p, v = o.pallet, o.vehicle
    boxes = {b.code: b for b in o.boxes}
    seen = set()
    ids = set()
    fleet = {}
    for t in result["pallets"]:
        require(t["id"] not in ids and 1 <= t["truck"] <= v.count)
        ids.add(t["id"])
        door = min(v.width, v.door_width or v.width)
        require(v.gap_x / 2 <= t["x"] <= v.length - p.length - v.gap_x / 2)
        require(
            (v.width - door + v.gap_y) / 2 <= t["y"] <= (v.width + door - v.gap_y) / 2 - p.width
        )
        peers = fleet.setdefault(t["truck"], [])
        for u in peers:
            require(
                abs(t["x"] - u["x"]) >= p.length + v.gap_x
                or abs(t["y"] - u["y"]) >= p.width + v.gap_y
            )
        peers.append(t)
        mass = 0
        top = 0
        known = {}
        loads = {}
        for a in t["items"]:
            key = a["code"]
            require(key in boxes and key not in seen)
            seen.add(key)
            b = boxes[key]
            require(b.stop == t["stop"] and a["grams"] == b.grams and b.height == a["height"])
            l, w = (b.width, b.length) if a["rotated"] else (b.length, b.width)
            require((not a["rotated"] or b.rotate) and (l, w) == (a["length"], a["width"]))
            x, y, z = a["x"], a["y"], a["z"]
            require(0 <= x <= p.length - l and 0 <= y <= p.width - w and z >= p.deck)
            if p.fixture:
                require(
                    a["column"] in (0, 1)
                    and x + l / 2 == 120
                    and y + w / 2 == 110 + 240 * a["column"]
                    and w <= 220
                    and a["layer"] <= 3
                )
            for u in known.values():
                require(
                    x + l <= u["x"]
                    or u["x"] + u["length"] <= x
                    or y + w <= u["y"]
                    or u["y"] + u["width"] <= y
                    or z + b.height <= u["z"]
                    or u["z"] + u["height"] <= z
                )
            parent = a["support"]
            if not parent:
                require(z == p.deck and a["layer"] == 1)
            else:
                require(parent in known)
                u = known[parent]
                require(a["layer"] == u["layer"] + 1 <= p.layers and z == u["z"] + u["height"])
                require(
                    u["x"] <= x <= u["x"] + u["length"] - l
                    and u["y"] <= y <= u["y"] + u["width"] - w
                )
                if p.fixture:
                    require(u["grams"] >= a["grams"])
                while parent:
                    loads[parent] += b.grams
                    require(loads[parent] <= boxes[parent].limit)
                    parent = known[parent]["support"]
            loads[key] = 0
            known[key] = a
            mass += b.grams
            top = max(top, z + b.height)
        require(mass > 0 and mass <= p.payload and t["grams"] == p.tare + mass)
        require(t["height"] == top <= min(v.height, v.door_height or v.height, p.max_height))
        if o.gantry:
            require(top <= 1600 and top + 30 <= min(v.height, v.door_height or v.height))
        require(t["robot"] == eligible(p, t["items"], boxes))
    for miss in result["missing"]:
        require(miss["code"] in boxes and miss["code"] not in seen and miss["reason"])
        seen.add(miss["code"])
    require(seen == set(boxes) and len(result["routes"]) == len(fleet))
    for i, r in enumerate(result["routes"], 1):
        require(i in fleet and r["truck"] == i)
        require(sum(t["grams"] for t in fleet[i]) <= v.capacity)
        require(timeline(fleet[i], p) == r["steps"])
