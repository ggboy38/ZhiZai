"""Visual layers outside the direct loader's collision envelope. Units in metres."""


def build(block, finish):
    # Trailer side panel, one cutaway. Geometry stretches with the order's dimensions.
    block(1.264, 4.6, 1.225, 0.06, 9.2, 2.45, 0)
    for z in (0.16, 0.42, 1.13, 2.39):
        block(1.228, 4.6, z, 0.012, 9.2, 0.067, 8)
        for i in range(46):
            block(1.221, 0.1 + 0.2 * i, z, 0.005, 0.069, 0.031, 1)
    for i in range(12):
        block(1.231, 0.39 + i * 0.76, 1.29, 0.018, 0.034, 2.18, 6)
    for x in (-1.2, 1.2):
        block(x, 4.6, -0.126, 0.092, 9.21, 0.19, 1)
        for i in range(36):
            block(x * 1.041, 0.13 + i * 0.255, -0.13, 0.008, 0.21, 0.059, 3 if i % 2 else 7)
    for i in range(36):
        block(0, 0.2 + i * 0.25, -0.002, 2.42, 0.007, 0.004, 8)
    finish("Liner")

    # Wall, ceiling beams, shelving, dock leveler and interlocked perimeter.
    block(0, 3, -0.235, 25, 25, 0.15, 8)
    for x in (-11, 11):
        block(x, 3, 3.6, 0.14, 25, 7.6, 0)
        block(x * 0.99, 3, 4.1, 0.1, 25, 2.2, 6)
        for y in range(-9, 16, 3):
            block(x * 0.98, y, 3.5, 0.22, 0.18, 7.5, 1)
    for y in (-9, 15):
        block(0, y, 3.6, 22, 0.16, 7.7, 0)
        block(0, y * 0.99, 1.1, 22, 0.16, 2.5, 2)
    block(0, 3, 7.5, 22, 24, 0.2, 0)
    for y in range(-8, 15, 3):
        block(0, y, 7.12, 22, 0.15, 0.52, 1)
        for x in (-7, -3, 1, 5, 9):
            block(x, y, 6.81, 2.9, 0.45, 0.09, 8)
            block(x, y, 6.75, 2.77, 0.38, 0.05, 7)
    for x in (-6.3, 6.3, 9):
        for i in range(6):
            y = -5 + i * 2.86
            for sign in (-1, 1):
                for edge in (-1, 1):
                    block(x + sign * 0.56, y + edge * 1.36, 2.1, 0.086, 0.08, 4.6, 2)
            for level in range(3):
                z = level * 1.45
                for sign in (-1, 1):
                    block(x + sign * 0.56, y, z, 0.1, 2.7, 0.156, 3)
                    centre = y + sign * 0.65
                    block(x, centre, z + 0.15, 1.08, 1.22, 0.15, 4)
                    block(x, centre, z + 0.72, 1.04, 1.15, 0.97, 10 if (i + level) % 3 else 5)
                    for edge in (-1, 1):
                        block(x, centre + edge * 0.34, z + 0.72, 1.051, 0.032, 0.986, 9)
                    block(x - 0.526 * (1 if x > 0 else -1), centre, z + 0.81, 0.01, 0.3, 0.18, 7)
    for sign in (-1, 1):
        x = 3.18 * sign
        for i in range(9):
            block(x, i * 1.5 - 3, 0.44, 0.086, 0.095, 1.2, 3)
            block(x, i * 1.5 - 3, -0.1, 0.18, 0.19, 0.12, 1)
        for h in (0.38, 0.99):
            block(x, 3, h, 0.067, 12, 0.061, 3)
        for i in range(60):
            block(sign * 2.66, -3.4 + i * 0.225, -0.154, 0.144, 0.188, 0.008, 3 if i % 2 else 1)
    # Infeed conveyor, control station and stack light.
    for x in (-2.03, -1.37):
        block(x, -3.35, 0.29, 0.065, 3.8, 0.15, 2)
        for y in (-5, -3.46, -1.66):
            block(x, y, 0.06, 0.06, 0.063, 0.45, 1)
    for i in range(33):
        block(-1.7, -1.48 - i * 0.115, 0.35, 0.58, 0.087, 0.07, 8)
    for y in (-2.92, -4.1):
        block(-1.7, y, 0.55, 0.36, 0.47, 0.33, 5)
        block(-1.7, y, 0.55, 0.05, 0.475, 0.336, 10)
        block(-1.8, y, 0.72, 0.112, 0.137, 0.008, 7)
        for i in range(9):
            block(-1.84 + i * 0.01, y, 0.726, 0.003 + i % 3 * 0.001, 0.088, 0.002, 1)
    block(1.72, -0.59, 0.49, 0.1, 0.1, 1.34, 1)
    block(1.72, -0.59, 1.23, 0.59, 0.11, 0.44, 2)
    block(1.72, -0.653, 1.24, 0.52, 0.018, 0.34, 1)
    for i in range(5):
        block(1.62, -0.664, 1.32 - i * 0.04, 0.18 + i * 0.022, 0.006, 0.013, 6)
    for i, color in enumerate((9, 3, 7)):
        block(1.95, -0.59, 1.51 + i * 0.095, 0.076, 0.08, 0.086, color)
    finish("Workshop")
