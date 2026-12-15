"""Run one local circuit script and exchange simulation snapshots with Geareo."""

import json
import math
import runpy
import sys
import traceback
from types import ModuleType

protocol = sys.stdout
sys.stdout = sys.stderr


class Circuit:
    def __init__(self):
        self.watches = set()
        self.inputs = {}
        self.angles = {}
        self.grabbers = {}
        self.buttons = {}
        self.pulses = set()
        self.motors = {}

    def watch(self, channel, signal):
        if not isinstance(signal, str) or not signal.strip():
            raise ValueError("A signal must be a nonempty string")
        key = (str(channel), signal)
        if len(self.watches) >= 128 and key not in self.watches:
            raise ValueError("This circuit already watches 128 signals")
        self.watches.add(key)
        return key

    def is_down(self, channel, signal):
        return self.inputs.get(self.watch(channel, signal), (False, False))[0]

    def was_pressed(self, channel, signal):
        return self.inputs.get(self.watch(channel, signal), (False, False))[1]

    def set_button(self, channel, signal, down):
        self.buttons[str(channel), signal] = bool(down)

    def press(self, channel, signal):
        self.pulses.add((str(channel), signal))

    def reply(self):
        reply = {
            "Watch": [{"Channel": channel, "Signal": signal}
                      for channel, signal in sorted(self.watches)],
            "Buttons": [{"Channel": channel, "Signal": signal, "Down": down}
                        for (channel, signal), down in self.buttons.items()],
            "Pulses": [{"Channel": channel, "Signal": signal}
                       for channel, signal in sorted(self.pulses)],
            "Motors": list(self.motors.values()),
        }
        self.buttons.clear()
        self.pulses.clear()
        self.motors.clear()
        return reply


circuit = Circuit()


class Stepper:
    def __init__(self, part):
        self.part = str(part)

    @property
    def angle(self):
        return circuit.angles.get(self.part)

    def get_angle(self):
        return self.angle

    def set_speed(self, degrees_per_second):
        speed = float(degrees_per_second)
        if not math.isfinite(speed) or not 0 <= speed <= 3600:
            raise ValueError("Speed must be between 0 and 3600 degrees per second")
        self._command("Speed", speed)

    def set_rotation_lock(self, locked=True):
        self._command("Locked", bool(locked))

    def set_velocity(self, degrees_per_second):
        velocity = float(degrees_per_second)
        if not math.isfinite(velocity) or abs(velocity) > 3600:
            raise ValueError("Velocity must be between -3600 and 3600 degrees per second")
        self._command("Velocity", velocity)

    def set_target_angle(self, degrees):
        target = float(degrees)
        if not math.isfinite(target) or abs(target) > 1_000_000:
            raise ValueError("Target angle must be between -1000000 and 1000000 degrees")
        self._command("Target", target)

    def _command(self, field, value):
        circuit.motors.setdefault(self.part, {"Part": self.part})[field] = value


def send(payload):
    print(json.dumps(payload, allow_nan=False, separators=(",", ":")), file=protocol, flush=True)


def main(path):
    api = ModuleType("geareo", "Channels and stepper bearings for a Geareo circuit.")
    api.watch = circuit.watch
    api.is_down = circuit.is_down
    api.was_pressed = circuit.was_pressed
    api.press = circuit.press
    api.set_button = circuit.set_button
    api.stepper = Stepper
    api.is_grabbing = lambda part: circuit.grabbers.get(str(part), False)
    sys.modules[api.__name__] = api
    script = runpy.run_path(path)
    tick = script.get("tick")
    if not callable(tick):
        raise TypeError("Define tick(dt) in the circuit script")
    send(circuit.reply())
    for line in sys.stdin:
        snapshot = json.loads(line)
        circuit.inputs = {
            (item["Channel"], item["Signal"]): (item["Down"], item["Pressed"])
            for item in snapshot["Inputs"]
        }
        circuit.angles = snapshot["Angles"]
        circuit.grabbers = snapshot.get("Grabbers", {})
        tick(snapshot["Dt"])
        send(circuit.reply())


if __name__ == "__main__":
    try:
        main(sys.argv[1])
    except Exception:
        send({"Error": traceback.format_exc(limit=12)})
