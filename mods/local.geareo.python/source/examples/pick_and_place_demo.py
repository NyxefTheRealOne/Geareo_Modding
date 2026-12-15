"""Transfer the crate between the two built-in trays."""

from collections import deque
from dataclasses import dataclass

import geareo

CHANNEL = "global"
TRANSFER = "arm_transfer"
TRANSFER_KEY = "key:T"
RELEASE = "arm_release"
GRABBER = "Tip grabber"
TRAY_YAW = (0.25, 48.25)
PARK = (0.0, 0.0, 0.0)
# The signs account for the original worm gear trains and bearing orientations.
JOINTS = (
    ("Base", -320.0, 1050.0),
    ("Shoulder", 220.0, 850.0),
    ("Elbow", 185.0, 1050.0),
)
sensors = [geareo.stepper(name + "_sensor") for name, _, _ in JOINTS]
motors = [geareo.stepper(name + "_motor") for name, _, _ in JOINTS]
geareo.watch(CHANNEL, TRANSFER)
geareo.watch(CHANNEL, TRANSFER_KEY)


@dataclass(frozen=True)
class Move:
    label: str
    pose: tuple
    grip: bool = False
    settle: float = 0.3


moves = deque()
source = 0
elapsed = 0.0
settled = 0.0


def start_transfer():
    pickup = TRAY_YAW[source]
    drop = TRAY_YAW[1 - source]
    moves.extend((
        Move("align with source", (pickup, 0.0, 0.0)),
        Move("approach", (pickup, -4.0, -50.0)),
        Move("pick up", (pickup, -15.0, -48.0), True),
        Move("lift", (pickup, -3.0, -45.0), True),
        Move("swing to destination", (drop, -3.0, -45.0), True),
        Move("lower", (drop, -10.0, -49.0), True),
        Move("drop", (drop, -10.0, -49.0), False, 0.8),
        Move("clear destination", (drop, -3.0, -45.0)),
        Move("park", PARK),
    ))
    print(f"Transfer from tray {'AB'[source]} to tray {'AB'[1 - source]}.")


def tick(dt):
    global source, elapsed, settled

    pressed = geareo.was_pressed(CHANNEL, TRANSFER)
    pressed |= geareo.was_pressed(CHANNEL, TRANSFER_KEY)
    angles = tuple(sensor.angle for sensor in sensors)
    if any(angle is None for angle in angles):
        return
    if not moves and pressed:
        start_transfer()

    move = moves[0] if moves else Move("park", PARK)
    errors = tuple(target - angle for target, angle in zip(move.pose, angles))
    for motor, error, (_, gain, limit) in zip(motors, errors, JOINTS):
        motor.set_velocity(max(-limit, min(limit, gain * error)))
    captured = geareo.is_grabbing(GRABBER)
    geareo.set_button(CHANNEL, RELEASE, not move.grip)
    if not moves:
        return

    elapsed += dt
    arrived = max(map(abs, errors)) < 1.15
    ready = captured if move.label == "pick up" else arrived
    if move.label == "drop":
        ready = arrived and not captured
    settled = settled + dt if ready else 0.0
    if settled >= move.settle:
        print(f"Completed {move.label}.")
        if move.label == "drop":
            source = 1 - source
        moves.popleft()
        elapsed = settled = 0.0
    elif elapsed > (58.0 if move.label == "swing to destination" else 38.0):
        print(f"Transfer stopped at {move.label}.")
        safe_yaw = angles[0]
        moves.clear()
        if move.label != "park":
            moves.extend((Move("retract", (safe_yaw, 0.0, 0.0)), Move("park", PARK)))
        elapsed = settled = 0.0

