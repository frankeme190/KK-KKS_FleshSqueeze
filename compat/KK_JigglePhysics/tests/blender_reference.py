import math
import sys


def add(a, b): return tuple(a[i] + b[i] for i in range(3))
def sub(a, b): return tuple(a[i] - b[i] for i in range(3))
def mul(a, value): return tuple(component * value for component in a)
def dot(a, b): return sum(a[i] * b[i] for i in range(3))
def cross(a, b): return (a[1]*b[2]-a[2]*b[1], a[2]*b[0]-a[0]*b[2], a[0]*b[1]-a[1]*b[0])
def length(a): return math.sqrt(dot(a, a))


def normalized(value, fallback=(0.0, 1.0, 0.0)):
    magnitude = length(value)
    if magnitude > 1.0e-7:
        return mul(value, 1.0 / magnitude)
    fallback_length = length(fallback)
    return mul(fallback, 1.0 / fallback_length) if fallback_length > 1.0e-7 else (0.0, 1.0, 0.0)


def lerp(a, b, factor):
    factor = max(0.0, min(1.0, factor))
    return add(a, mul(sub(b, a), factor))


def rotate_from_to(source, target, value):
    source = normalized(source)
    target = normalized(target, source)
    cosine = max(-1.0, min(1.0, dot(source, target)))
    if cosine > 0.999999:
        return value
    if cosine < -0.999999:
        axis = normalized(cross(source, (1.0, 0.0, 0.0)), cross(source, (0.0, 1.0, 0.0)))
        return sub(mul(axis, 2.0 * dot(axis, value)), value)
    axis = normalized(cross(source, target))
    sine = math.sqrt(max(0.0, 1.0 - cosine * cosine))
    return add(add(mul(value, cosine), mul(cross(axis, value), sine)), mul(axis, dot(axis, value) * (1.0 - cosine)))


def quat_normalized(q):
    magnitude = math.sqrt(sum(value*value for value in q))
    return tuple(value/magnitude for value in q) if magnitude > 1.0e-8 else (0.0, 0.0, 0.0, 1.0)


def quat_from_to(source, target):
    source = normalized(source)
    target = normalized(target, source)
    cosine = max(-1.0, min(1.0, dot(source, target)))
    if cosine > 0.999999:
        return (0.0, 0.0, 0.0, 1.0)
    if cosine < -0.999999:
        axis = normalized(cross(source, (1.0, 0.0, 0.0)), cross(source, (0.0, 1.0, 0.0)))
        return (axis[0], axis[1], axis[2], 0.0)
    axis = cross(source, target)
    return quat_normalized((axis[0], axis[1], axis[2], 1.0+cosine))


def quat_mul(a, b):
    return (a[3]*b[0]+a[0]*b[3]+a[1]*b[2]-a[2]*b[1],
            a[3]*b[1]-a[0]*b[2]+a[1]*b[3]+a[2]*b[0],
            a[3]*b[2]+a[0]*b[1]-a[1]*b[0]+a[2]*b[3],
            a[3]*b[3]-a[0]*b[0]-a[1]*b[1]-a[2]*b[2])


def quat_slerp(a, b, factor):
    factor = max(0.0, min(1.0, factor))
    cosine = sum(a[i]*b[i] for i in range(4))
    if cosine < 0.0:
        b = tuple(-value for value in b)
        cosine = -cosine
    if cosine > 0.9995:
        return quat_normalized(tuple(a[i]+(b[i]-a[i])*factor for i in range(4)))
    theta = math.acos(max(-1.0, min(1.0, cosine)))
    sine = math.sin(theta)
    left, right = math.sin((1.0-factor)*theta)/sine, math.sin(factor*theta)/sine
    return tuple(a[i]*left+b[i]*right for i in range(4))


def compute_pose_rotation(animated, animated_direction, simulated_direction, parent_rolling, blend, inherit):
    delta = quat_slerp(quat_from_to(animated_direction, simulated_direction), (0.0, 0.0, 0.0, 1.0), 1.0-blend)
    inverse_parent = (-parent_rolling[0], -parent_rolling[1], -parent_rolling[2], parent_rolling[3])
    parent_rotation = quat_slerp(inverse_parent, (0.0, 0.0, 0.0, 1.0), 1.0-blend) if inherit else (0.0, 0.0, 0.0, 1.0)
    rolling = quat_mul(quat_slerp(parent_rolling, (0.0, 0.0, 0.0, 1.0), blend), delta)
    return quat_mul(quat_mul(parent_rotation, delta), animated), rolling


def elasticity_error(value, target, desired_length, soften):
    error = min(length(sub(value, target)) / max(0.0001, desired_length), 1.0)
    return math.pow(error, soften * soften)


def constrain_angle(working, parent_desired, parent_aim_pose, parent_aim, pose_direction, desired_length, angle, soften):
    parent_aim_pose = normalized(parent_aim_pose, pose_direction)
    parent_aim = normalized(parent_aim, parent_aim_pose)
    pose_direction = normalized(pose_direction, parent_aim_pose)
    current_length = length(sub(working, parent_desired))
    constraint_target = rotate_from_to(parent_aim_pose, parent_aim, mul(pose_direction, current_length))
    target = add(parent_desired, constraint_target)
    error = elasticity_error(working, target, desired_length, soften)
    return lerp(working, target, angle * angle * error), target


def constrain_length(parent, point, rest_length, strength, fallback):
    direction = normalized(sub(point, parent), fallback)
    return lerp(point, add(parent, mul(direction, max(0.0001, rest_length))), strength)


def constrain_backward(working, parent_working, pose, parent_pose, child_pose, child_working,
                       desired_length, child_length, angle, soften, child_elasticity):
    aim_pose = normalized(sub(child_pose, parent_pose), sub(pose, parent_pose))
    aim = normalized(sub(child_working, parent_working), aim_pose)
    parent_to_self = normalized(sub(pose, parent_pose), aim_pose)
    target = add(parent_working, rotate_from_to(aim_pose, aim, mul(parent_to_self, length(sub(working, parent_working)))))
    error = elasticity_error(working, target, desired_length, soften)
    backward = lerp(working, target, angle * angle * error)
    child_direction = normalized(sub(backward, child_working), sub(pose, child_pose))
    return lerp(backward, add(child_working, mul(child_direction, child_length)), child_elasticity * 0.5)


def integrate(current, previous, parent_current, parent_previous, air_drag, friction, gravity, gravity_scale, wind, dt):
    velocity = sub(current, previous)
    local_velocity = sub(velocity, sub(parent_current, parent_previous))
    inherited_velocity = sub(velocity, local_velocity)
    result = add(current, mul(inherited_velocity, 1.0 - air_drag))
    result = add(result, mul(local_velocity, 1.0 - friction))
    result = add(result, mul(gravity, gravity_scale * dt * dt))
    return add(result, mul(wind, dt * dt))


def noise_hash(x, y, z, w=0):
    value = math.sin(x * 12.9898 + y * 78.233 + z * 37.719 + w * 17.389) * 43758.5453
    return value - math.floor(value)


def smooth(value): return value * value * (3.0 - 2.0 * value)


def noise3(x, y, z, wi=0):
    xi, yi, zi = math.floor(x), math.floor(y), math.floor(z)
    u, v, s = smooth(x-xi), smooth(y-yi), smooth(z-zi)
    x00 = noise_hash(xi, yi, zi, wi)*(1-u) + noise_hash(xi+1, yi, zi, wi)*u
    x10 = noise_hash(xi, yi+1, zi, wi)*(1-u) + noise_hash(xi+1, yi+1, zi, wi)*u
    x01 = noise_hash(xi, yi, zi+1, wi)*(1-u) + noise_hash(xi+1, yi, zi+1, wi)*u
    x11 = noise_hash(xi, yi+1, zi+1, wi)*(1-u) + noise_hash(xi+1, yi+1, zi+1, wi)*u
    return (x00*(1-v)+x10*v)*(1-s) + (x01*(1-v)+x11*v)*s


def noise4(x, y, z, w):
    wi = math.floor(w)
    t = smooth(w-wi)
    return noise3(x, y, z, wi)*(1-t) + noise3(x, y, z, wi+1)*t


def wind_force(unity_position, unity_direction, speed, scale, evolution):
    position = (unity_position[0], unity_position[2], unity_position[1])
    direction = normalized((unity_direction[0], unity_direction[2], unity_direction[1]), (1.0, 0.0, 0.0))
    if scale <= 0.0:
        blender_force = mul(direction, speed)
    else:
        offset = mul(direction, speed * evolution)
        x, y, z = position[0]/scale+offset[0], position[1]/scale+offset[1], position[2]/scale+offset[2]
        noise = noise4(x, y, z, evolution) if evolution > 0.0 else noise3(x, y, z)
        turbulence = noise*2.0-1.0
        up = (0.0, 0.0, 1.0)
        if abs(dot(direction, up)) > 0.99:
            up = (1.0, 0.0, 0.0)
        perpendicular1 = normalized(cross(direction, up))
        perpendicular2 = normalized(cross(direction, perpendicular1))
        tx = noise3(x+100.0, y, z)*2.0-1.0
        ty = noise3(x, y+100.0, z)*2.0-1.0
        blender_force = add(add(mul(direction, speed*(1.0+turbulence*0.5)), mul(perpendicular1, tx*speed*0.3)), mul(perpendicular2, ty*speed*0.3))
    return (blender_force[0], blender_force[2], blender_force[1])


def trace(rate):
    dt = 1.0 / rate
    positions = [(0.0, -1.0, 0.0), (0.0, 0.0, 0.0), (0.0, 1.0, 0.0), (0.0, 2.0, 0.0)]
    previous = list(positions)
    desired = list(positions)
    rows = []
    for frame in range(240):
        root = (0.15*math.sin(frame*0.07), 0.0, 0.0)
        child = (root[0]+0.04*math.sin(frame*0.09), 1.0, 0.0)
        tail = add(child, sub(child, root))
        back = add(root, sub(root, child))
        back_parent = add(root, mul(sub(root, child), 2.0))
        poses = [back, root, child, tail]
        parent_poses = [back_parent, back, root, child]
        lengths = [max(length(sub(back, back_parent)), 0.01)] + [max(length(sub(poses[i], parent_poses[i])), 0.01) for i in range(1, 4)]
        working = [back]
        for index in range(1, 4):
            settings_parent = index > 1
            owner = index-1 if settings_parent else index
            working.append(integrate(positions[index], previous[index], positions[index-1], previous[index-1],
                                     0.0, 0.1, (0.0, -9.81, 0.0), 1.0, (0.0, 0.0, 0.0), dt))
        desired[1] = working[1] = lerp(working[1], poses[1], 0.8*0.8)
        desired[0] = add(desired[1], sub(root, child))
        for index in (2, 3):
            parent = index-1
            grandparent = parent-1
            result, target = constrain_angle(
                working[index], desired[parent], sub(parent_poses[index], parent_poses[parent]),
                sub(desired[parent], desired[grandparent]), sub(poses[index], parent_poses[index]),
                lengths[index], 0.6, 0.3)
            desired[index] = result
            desired[index] = constrain_length(desired[parent], desired[index], lengths[index], 0.8*0.8, sub(poses[index], parent_poses[index]))
            working[index] = desired[index]
        previous = list(positions)
        positions = list(working)
        rows.append((frame, positions))
    return rows


def write_vector(handle, label, value):
    handle.write(label + "," + ",".join("%.12g" % item for item in value) + "\n")


def main(path):
    with open(path, "w", encoding="ascii", newline="\n") as handle:
        angle, _ = constrain_angle((0.4, 1.2, -0.2), (0.1, 0.2, 0.0), (0.0, 1.0, 0.0),
                                   (0.25, 0.95, 0.0), (0.1, 1.0, 0.2), 1.1, 0.6, 0.3)
        write_vector(handle, "ANGLE", angle)
        backward = constrain_backward((0.3, 1.1, 0.1), (0.0, 0.2, 0.0), (0.1, 1.0, 0.0),
                                      (0.0, 0.0, 0.0), (0.2, 2.0, 0.1), (0.25, 2.1, 0.0),
                                      1.0, 1.0, 0.6, 0.3, 0.64)
        write_vector(handle, "BACKWARD", backward)
        write_vector(handle, "WIND0", wind_force((0.2, 1.1, -0.4), (1.0, 0.2, 0.1), 0.5, 2.0, 0.0))
        write_vector(handle, "WIND4", wind_force((0.2, 1.1, -0.4), (1.0, 0.2, 0.1), 0.5, 2.0, 1.7))
        parent_rolling = quat_from_to((0.0, 1.0, 0.0), (0.0, 0.5, 0.866025403784))
        pose, rolling = compute_pose_rotation((0.0, 0.0, 0.0, 1.0), (0.0, 1.0, 0.0),
                                              (0.5, 0.866025403784, 0.0), parent_rolling, 0.65, True)
        handle.write("POSE," + ",".join("%.12g" % item for item in pose) + "\n")
        handle.write("ROLL," + ",".join("%.12g" % item for item in rolling) + "\n")
        for rate in (20, 30, 60):
            for frame, positions in trace(rate):
                flat = []
                for position in positions:
                    flat.extend(position)
                handle.write("TRACE,%d,%d,%s\n" % (rate, frame, ",".join("%.12g" % value for value in flat)))


if __name__ == "__main__":
    main(sys.argv[1])
