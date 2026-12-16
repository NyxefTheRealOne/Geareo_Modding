# First Person for Geareo

Start a project simulation and click **FPS** beneath the Stop button. The center crosshair shows where you’re looking. Walk with **WASD** on QWERTY or **ZQSD** on AZERTY, hold **Left Shift** to sprint, and press **Space** to jump.

Walk into loose objects to push them. Sprinting gives you a stronger push. Press **Esc** on foot to return to the orbit camera. Pausing or stopping the simulation also exits first person.

Under **Settings → Edit Shortcuts**, use the four **Move** bindings and **First Person: Sprint** or **First Person: Jump** to change the keys. Both cameras use the game’s **Mouse Sensitivity** setting.

On foot, keyboard signals go to the project's `fps_by_foot` channel. Assign any parts you want to control on foot to that channel.

Find **Follow Camera** next to **Camera** in **Auxiliary**. Place it on your build and set **Keyboard channel** in its inspector. In orbit view, click the block to enter. On foot, aim the crosshair at a nearby Follow Camera and press the displayed interaction key. It uses the block's configured keyboard or mouse signal, with **E** as the default.

Move the mouse to orbit the block and scroll to zoom. **Esc** returns you to the view you entered from, including your previous position and heading if you were on foot. The **Keyboard channel** controls where your keys go while following.

Requires Geareo Mod Loader. The package was built for Geareo 0.12.0 (build 203).
 
## Build from source

Run Geareo with the Mod Loader and BepInEx installed to generate the game references. Build with the .NET 6 targeting pack using `dotnet build source/FirstPerson.csproj -c Release -p:BepInExRoot="<absolute path to BepInEx>"` from this folder.
