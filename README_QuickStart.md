# S1-65-VR — Quick Start

Short note: Only the most essential steps for quick startup and testing (for developers/testers).

Prerequisites
- Recommended Unity version: 6000.3.11f1 or a compatible newer version.
- If using a real VR device, connect and enable it and ensure the XR Device Simulator is disabled; if using the XR Device Simulator, enable the Simulator (do not enable both).

Build download
- Prebuilt Unity builds for macOS and Windows are available here: [Download Builds](https://uao365-my.sharepoint.com/personal/a1949402_adelaide_edu_au/_layouts/15/onedrive.aspx?id=%2Fpersonal%2Fa1949402%5Fadelaide%5Fedu%5Fau%2FDocuments%2FUnity%20Builds&viewid=e7fa8ec0%2Dedf7%2D482d%2Dbef5%2Dc09d8b872504&sharingv2=true&fromShare=true&at=9&CID=52448b10%2D61aa%2D4262%2Dbd89%2D5b10eae50194&FolderCTID=0x01200053F6CF22CF6C4242B2FEBF48B054326D&view=0)
- After downloading, select the package for your operating system, extract it, and launch the application.

Real VR Testing Setup

1. Power on the Meta Quest Pro headset.
2. Connect the headset to the PC using a USB-C cable.
3. Open Meta Horizon Link on the PC and make sure the headset is detected.
4. Put on the headset and press the Meta button on the right controller.
5. Select `USB Link` to enter the Quest Link environment.
6. Open the project in the recommended Unity version listed above.
7. Open the required scene and click `Play` in the Unity Editor.
8. The application will run directly in the Meta Quest Pro headset.

Quick steps
1. Open the project
   - Open the project root folder with Unity Hub.
2. Open the multiplayer kitchen scene
   - Open: `Assets/Project/Scene/MultipleScene/multiple_scene_kitchen.unity`
3. Start Host (local machine acts as server and local player)
   - Press Unity Play and wait for the Netcode panel to appear in the top-left corner.
   - Default IP: `127.0.0.1`, default port: `7788`. Click `Start Host`.
4. Start Client (same machine or another LAN device)
   - For same-machine testing use `127.0.0.1`; for LAN testing enter the Host machine's LAN IP (e.g. `192.168.x.x`) and click `Start Client`.
5. Exit and data recording
   - In Editor or build press `ESC` or click the `Exit (ESC)` UI button to exit.
   - The Host writes records to the `VR_Recordings/` folder at the project root (CSV files).
   - Main filename examples: `VRData_Wide_YYYYMMDD_HHMMSS.csv`, `EventLog_YYYYMMDD_HHMMSS.csv`, `PlayerStats_YYYYMMDD_HHMMSS.csv`.
   - Note: these CSV files are written automatically by the Host; built applications also write to the same directory, typically next to the executable, though the exact path can vary by platform and build settings.
      - Platform note: These Datalog files are recorded automatically when the Host starts; on macOS the interfaces used to view or export these records are only available in the Unity Editor (Play Mode), so standalone macOS builds cannot view these realtime data inside the application; on Windows both the Editor and built applications can typically access and view the generated record files.

Common keys (minimal set)
- Grab: Grip Trigger
- Chop: Front Trigger
- Start timer / Jump: `A`
- Exit / Stop Play Mode: `ESC`

VR controllers (Meta Quest Pro)
- `Left controller joystick`: move the player forward, backward, left, and right.
- `Right controller joystick`: control view direction.
- `Right Grip Trigger` (side): grab and release objects. Keep holding while moving an object.
- `Right Front Trigger`: chop.
- `Right A`: start the order timer and also Jump.

Keyboard (XR Device Simulator)
- `W` / `A` / `S` / `D`: Move on the horizontal plane
- `Q` / `E`: Move up and down
- Mouse movement: rotate the current manipulation target
- `Space`: hold to manipulate the right hand
- `T`: toggle continuous left-hand manipulation
- `Y`: toggle continuous right-hand manipulation
- `Escape`: stop the current simulator manipulation
- `V`: reset simulator pose
- `Space + G`: right-hand Grip, used to grab or release
- `Space + B`: right-hand Primary Button, used to jump
- `1`: start the order timer
- `2`: stop the order timer
- `Space + Left Mouse Button`: chopping fallback

Quick troubleshooting tips
- Cannot grab / interact: confirm you are not running the Simulator and a real VR device simultaneously — choose one.
- Client cannot connect: confirm Host is started, IP/port are correct, LAN and firewall settings allow communication.

File location: This quick start file is located at the project root. Good luck testing!
