"""Independent checks of uploaded observations. Unity still owns execution."""

from math import cos, dist, sin

HOME = [0, 1.373985768, -1.722761363, 0.348775596, 0, 0]


def multiply(a, b):
    x, y, z, w = a
    i, j, k, s = b
    return [
        w * i + x * s + y * k - z * j,
        w * j + y * s + z * i - x * k,
        w * k + z * s + x * j - y * i,
        w * s - x * i - y * j - z * k,
    ]


def inverse(r):
    return [-r[0], -r[1], -r[2], r[3]]


def rotate(r, v):
    return multiply(multiply(r, [*v, 0]), inverse(r))[:3]


def relative(tcp, parcel):
    r = inverse(tcp[3:])
    vector = [parcel[j] - tcp[j] for j in range(3)]
    return rotate(r, vector) + multiply(r, parcel[3:])


def matches(a, b):
    return (
        dist(a[:3], b[:3]) < 0.0002
        and min(dist(a[3:], b[3:]), dist(a[3:], [-x for x in b[3:]])) < 0.0003
    )


def forward(q):
    yaw, shoulder, elbow, wrist, turn, roll = q
    radius = 0.43 * cos(shoulder) + 0.4 * cos(shoulder + elbow)
    height = 0.23 + 0.43 * sin(shoulder) + 0.4 * sin(shoulder + elbow)

    def axis(i, angle):
        r = [0, 0, 0, cos(angle / 2)]
        r[i] = sin(angle / 2)
        return r

    r = multiply(axis(1, yaw), axis(0, -shoulder - elbow - wrist))
    r = multiply(multiply(r, axis(1, turn)), axis(2, roll))
    dx, dy, dz = rotate(r, [0, -0.12, 0])
    return [radius * sin(yaw) + dx, height + dy, radius * cos(yaw) + dz, *r]
