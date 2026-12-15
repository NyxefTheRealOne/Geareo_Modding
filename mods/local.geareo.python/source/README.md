# Geareo Python circuits and stepper motors

Install **Geareo Python Circuits** under **Mods → Mod repo**. Enable it under **Installed** and restart Geareo. Install CPython 3 with Tkinter to use the script editor.

In the Circuit block properties, choose **New Python script** or enter a filename and choose **Edit Python script**. The editor opens in a separate window with syntax highlighting, line numbers, and automatic indentation. **Ctrl+Space** completes API names, **Ctrl+Enter** checks syntax, and **Ctrl+S** saves.

Scripts are saved to `BepInEx/config/GeareoMods/local.geareo.python/scripts`. Restart the simulation after saving to reload a script. A Circuit block can run Python with a regular circuit assigned.

Place a **Stepper Motor** or enable **Python stepper** in a Bearing’s properties. Attach the housing and shaft as you would for a regular bearing. Give the motor a unique part name and pass that name to `stepper()`. You can also use its part ID, for example `stepper("id:24")`.

## Built-in pick-and-place demo

Open **Sandbox → Open File → _builtin → Python Stepper Demo**. Start the simulation and press the orange **Transfer box** button or T. The arm picks up the box, moves it to the other tray, and parks. Press again after it parks to bring the box back.

Enable **Python angle sensor** on a Bearing to read its rotation with `stepper(name).angle`. This mode disables the bearing motor and spring and ignores drive commands. The demo reads three sensor bearings and sends velocity commands to their separate geared motors.

## Python API

A script must define `tick(dt)`. The simulation passes elapsed simulated seconds since the last call. Module variables persist for the current simulation. Scripts run in a separate CPython process and outputs are applied after Python sends its response.

| API | Behavior |
| --- | --- |
| `watch(channel, signal)` | Subscribe before the first tick. Pass a channel name or numeric channel ID. Use a message name such as `"ready"` or a Geareo keyboard signal such as `"key:Space"`. |
| `is_down(channel, signal)` | Read whether the signal is currently held. Also subscribes if needed. |
| `was_pressed(channel, signal)` | Read whether the signal rose since the previous Python tick. Also subscribes if needed. |
| `press(channel, signal)` | Send a momentary signal using the circuit block's transmitter. |
| `set_button(channel, signal, down)` | Hold or release a signal until a later call or the end of the simulation. |
| `stepper(name).angle` | Read the shaft angle in degrees relative to the starting position, including full turns. Returns `None` when the motor is unavailable. |
| `is_grabbing(name)` | Read whether a grabber holds a part. |
| `stepper(name).set_velocity(degrees_per_second)` | Run a motor at a signed shaft velocity until a new drive command. |
| `stepper(name).set_speed(degrees_per_second)` | Set the maximum travel speed. The default is 180°/s. |
| `stepper(name).set_target_angle(degrees)` | Set an absolute shaft angle relative to the starting position. A target of 450° means one full turn plus 90°. |
| `stepper(name).set_rotation_lock(locked)` | Hold the current angle while locked. Unlocking resumes travel toward the last target. |

Use the Circuit block's **Global** transmitter mode for channel-wide output. Use a keyboard-enabled channel for physical keys. To send a signal between parts, enter the same message name in the receiving part's signal selector. Script output and errors appear in the latest `BepInEx/LogOutput*.log`. Use Python files you trust. Imported Geareo projects can reference an installed local script by filename.

The mod targets Geareo 0.12.0 on Windows. Set the Python executable in `BepInEx/config/GeareoMods/local.geareo.python/python.cfg`.
