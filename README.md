# S1-65-VR

S1-65-VR is a Unity-based multiplayer VR kitchen collaboration project. It supports LAN multiplayer, XR interaction, player head and hand synchronization, ingredient and object spawning, chopping, cooking, plating, serving, order timing, and host-side VR behavior data logging.

## Project Information

- Unity version: `6000.3.11f1` or a compatible newer version
- Project name: `S1-65-VR`
- Render pipeline: Universal Render Pipeline, URP
- XR framework: OpenXR + XR Interaction Toolkit
- Multiplayer networking: Unity Netcode for GameObjects
- Input system: Unity Input System
- Default multiplayer scene: `Assets/Project/Scene/MultipleScene/multiple_scene_kitchen.unity`

## VR Device Requirements

The real VR controls in this project have been tested with `Meta Quest Pro`. The controller instructions in this README are based on Meta Quest Pro controllers.

The project is built on OpenXR and XR Interaction Toolkit, so other OpenXR-compatible VR devices may be adaptable. However, button mappings are not guaranteed to match directly. If a different VR device is used, the following items may need to be checked or adjusted:

- Left and right controller joystick input
- Grip Trigger input for grabbing
- Front Trigger input for chopping
- `A` / Primary Button input for timer start and jump
- XR Interaction Toolkit Input Action bindings

## Main Features

- Multiplayer VR kitchen collaboration
- Host / Client LAN connection
- VR player head, left hand, and right hand synchronization
- Network player spawning and player identity synchronization
- Ingredient spawning and plate spawning
- Interactive object spawning, grabbing, carrying, and releasing
- Network object grab ownership control
- Ingredient chopping system
- Pot cooking system
- Plate and food attachment system
- Serving zone detection and order completion checking
- Recipe and order timer system
- Host-side VR pose, event, and player statistics CSV logging
- Exit through ESC or the in-game UI button

## Main Dependencies

Project dependencies are listed in `Packages/manifest.json`:

- `com.unity.netcode.gameobjects` `2.11.2`
- `com.unity.xr.interaction.toolkit` `3.3.1`
- `com.unity.xr.management` `4.5.4`
- `com.unity.xr.openxr` `1.16.1`
- `com.unity.inputsystem` `1.19.0`
- `com.unity.render-pipelines.universal` `17.3.0`
- `com.unity.ai.navigation` `2.0.11`
- `com.unity.postprocessing` `3.5.1`
- `com.unity.ugui` `2.0.0`
- `com.unity.visualscripting` `1.9.10`

## Project Structure

```text
Assets/Project/
|-- Player/
|   |-- Player.prefab
|   `-- NetworkPlayer/
|       `-- NetworkPlayer.prefab
|-- Prefabs/
|   |-- CuttingBoard.prefab
|   |-- Plate.prefab
|   |-- Tomato.prefab
|   |-- TomatoPieces.prefab
|   |-- TomatoSoup.prefab
|   `-- Udon.prefab
|-- Recipes/
|   |-- Burger.asset
|   `-- TomatoSoupMenu.asset
|-- Scene/
|   |-- MultipleScene/
|   |   `-- multiple_scene_kitchen.unity
|   `-- Singleplayer/
|       `-- Single_scene_kitchen.unity
`-- Scripts/
    |-- DataloggingSystem/
    |-- Gameplay/
    |   |-- ChoppingSystem/
    |   |-- Ingredient/
    |   |-- PlateSystem/
    |   |-- Pot/
    |   |-- RecipeSystem/
    |   |-- ServingZone/
    |   `-- Spawner/
    |-- Multipleplayer/
    `-- Utilities/
```

## Usage Guide

### Build Download

The prebuilt Unity builds for macOS and Windows are available here:

[Download Builds](https://uao365-my.sharepoint.com/personal/a1949402_adelaide_edu_au/_layouts/15/onedrive.aspx?id=%2Fpersonal%2Fa1949402%5Fadelaide%5Fedu%5Fau%2FDocuments%2FUnity%20Builds&viewid=e7fa8ec0%2Dedf7%2D482d%2Dbef5%2Dc09d8b872504&sharingv2=true&fromShare=true&at=9&CID=52448b10%2D61aa%2D4262%2Dbd89%2D5b10eae50194&FolderCTID=0x01200053F6CF22CF6C4242B2FEBF48B054326D&view=0)

After downloading, select the package for your operating system, extract it, and launch the application.

### Real VR Testing Setup

1. Power on the Meta Quest Pro headset.
2. Connect the headset to the PC using a USB-C cable.
3. Open Meta Horizon Link on the PC and make sure the headset is detected.
4. Put on the headset and press the Meta button on the right controller.
5. Select `USB Link` to enter the Quest Link environment.
6. Open the project in the recommended Unity version listed above.
7. Open the required scene and click `Play` in the Unity Editor.
8. The application will run directly in the Meta Quest Pro headset.

### 1. Open The Project

1. Open the project root folder with Unity Hub.
2. Unity `6000.3.11f1` or a compatible newer version is recommended.
3. Wait for Unity to import Packages and Assets.

### 2. Open The Multiplayer Kitchen Scene

Open the following scene:

```text
Assets/Project/Scene/MultipleScene/multiple_scene_kitchen.unity
```

This scene is enabled in Build Settings and is the main scene for running the project.

### 3. Start Host

1. Press Unity Play.
2. A Netcode connection panel appears in the top-left corner.
3. The default IP is:

```text
127.0.0.1
```

4. The default port is:

```text
7788
```

5. Click:

```text
Start Host
```

After the Host starts, it acts as both the server and a local player, and data recording begins.

### 4. Start Client

The Client can run on the same machine or another machine on the same LAN.

#### Local Test

If Host and Client are tested on the same machine, use:

```text
127.0.0.1
```

#### LAN Test

If the Client runs on another machine, enter the Host machine's LAN IP address, for example:

```text
192.168.x.x
```

Then click:

```text
Start Client
```

If the connection fails, check:

- Whether the Host has started
- Whether the IP address is correct
- Whether the port is consistently set to `7788`
- Whether the firewall allows Unity or the built application to access the network
- Whether the port is already in use by another program

### 5. Exit The Game

Use:

```text
ESC
```

or click:

```text
Exit (ESC)
```

In the Unity Editor, this stops Play Mode. In a built version, this exits the application.

## Building The Application

The project can be built as a macOS or Windows application through Unity Build Settings.

### 1. Open Build Settings

In the Unity menu, select:

```text
File > Build Profiles
```

or:

```text
File > Build and Run
```

Make sure the following scene is included and enabled:

```text
Assets/Project/Scene/MultipleScene/multiple_scene_kitchen.unity
```

### 2. Build The macOS Application

1. Select `macOS` as the Platform.
2. If the current platform is not macOS, click `Switch Platform`.
3. Click `Build`.
4. Choose an output folder, for example:

```text
Builds/macOS/
```

5. Unity generates a `.app` application file.

After launching the `.app`, use the same flow as in the Unity Editor: choose `Start Host` or `Start Client` in the top-left Netcode panel.

### 3. Build The Windows Application

1. Select `Windows` as the Platform.
2. If the current platform is not Windows, click `Switch Platform`.
3. Click `Build`.
4. Choose an output folder, for example:

```text
Builds/Windows/
```

5. Unity generates an `.exe` executable file and the corresponding data folder.

After launching the `.exe`, use the same flow as in the Unity Editor: choose `Start Host` or `Start Client` in the top-left Netcode panel.

### 4. Multiplayer In Built Versions

The multiplayer flow in a built version is the same as in the Editor:

1. On the first device, click `Start Host`.
2. On other devices, enter the Host device's LAN IP address.
3. Click `Start Client` on the Client devices.
4. The default port is `7788`.
5. Use `ESC` or `Exit (ESC)` to exit the application.

LAN multiplayer notes:

- Host and Client should be on the same LAN, or the networks must be able to reach each other.
- The Client should enter the Host device's LAN IP address, not `127.0.0.1`.
- macOS or Windows firewall may block network access for the built application. Allow network access if prompted.
- If Host startup fails, check whether UDP port `7788` is already in use.

Built versions also generate recording data. A `VR_Recordings/` folder may appear near the output directory and stores the CSV data recorded by the Host.

## Basic Gameplay Flow

1. Players enter the multiplayer kitchen scene.
2. The Host starts the room, and other players join as Clients.
3. Players get ingredients or plates from spawn points.
4. Players grab ingredients and move them to the appropriate processing area.
5. Ingredients that need chopping are placed on the cutting board.
6. Ingredients that need cooking are placed into the pot.
7. After cooking is complete, the food is placed on a plate.
8. The completed dish is delivered to the serving zone.
9. The system checks whether the dish is complete and updates the order result.
10. The Host continuously records player poses, interaction events, and statistics.

## Core Systems

### Multiplayer Networking System

- `NetworkUI.cs`  
  Provides the Host / Client startup interface and supports IP and port input.

- `NetworkPlayerMovement.cs`  
  A simple network player movement script. The Owner reads local input and synchronizes position through a `NetworkVariable`.

- `VRNetworkFollow.cs`  
  Synchronizes the VR player's body, head, left hand, and right hand poses.

- `NetworkGrabOwnership.cs`  
  Controls network object grab ownership to prevent multiple players from controlling the same object at the same time.

- `PlayerIdentity.cs`  
  Assigns and synchronizes player IDs for network players.

- `PlayerSpawner.cs`  
  Handles network player spawning.

### Ingredient And Object Spawning System

- `IngredientSpawner.cs`  
  Spawns ingredient Prefabs for players to grab and use in the kitchen.

- `PlateSpawner.cs`  
  Spawns plate Prefabs for plating and serving.

Related Prefabs are located in:

```text
Assets/Project/Prefabs/
```

Objects include:

- `Tomato.prefab`
- `Plate.prefab`

### VR Carrying And Interaction System

- `AvatarHandCarryController.cs`  
  Handles carrying objects in the player's hand, releasing objects, and releasing objects to nearby pots or cutting boards.

- `CarryableItemState.cs`  
  Stores whether an object is currently carried by the hand.

- `VRItemSubmitter.cs`  
  Submits VR grabbed objects to receiver systems such as cutting boards or pots.

### Chopping System

- `CuttingBoardController.cs`  
  Controls cutting board logic, including ingredient snapping, chopping input, chopping timer, product spawning, and network synchronization.

- `CuttingBoardRecipeDatabase.cs`  
  Maintains mappings from ingredients to chopped product Prefabs.

- `IngredientToProductMap.cs`  
  Defines the mapping data between one ingredient and one product Prefab.

### Cooking System

- `PotController.cs`  
  Controls pot logic, including receiving ingredients, cooking timer, state changes, and automatic or manual plating.

- `PotRecipeDatabase.cs`  
  Manages ingredients accepted by the pot and their recipes.

- `PotState.cs`  
  Defines pot states.

- `PotVisual.cs`  
  Updates pot visuals based on the current pot state.

### Plate And Serving System

- `Plate.cs`  
  Provides the food placement point on a plate.

- `PlateContentFollower.cs`  
  Attaches food content to a plate and makes it follow the plate.

- `ServingZoneController.cs`  
  Detects dishes in the serving zone, checks whether an order is complete, and updates UI, audio, visual feedback, and statistics.

- `ServingZoneRecipeDatabase.cs`  
  Maintains mappings for recognizable and completed dishes.

### Recipe And Order System

- `RecipeMenuData.cs`  
  ScriptableObject recipe data, including recipe name, ingredient list, chopping requirement, cooking requirement, cooking time, and order time limit.

- `RecipeBoardNetworkUI.cs`  
  Synchronizes recipe display and countdown timer over the network.

- `RecipeBoardInputControllor.cs`  
  Controls starting and stopping the recipe timer.

#### How to create a recipe

- Purpose: Create a `RecipeMenuData` ScriptableObject that describes the recipe name, ingredients and required processing; the system uses this data to determine order completion.
- Steps (summary):
  1. In Unity, create a new `RecipeMenuData` ScriptableObject (in the Project window right-click → `Create` → `Recipe System` → `RecipeMenuData`).
  2. Save the asset under `Assets/Project/Recipes/` for easier management and packaging.
  3. Fill in the required fields in the Inspector (see below).
- Required fields:
  - Recipe name (Name)
  - Ingredient list: each entry includes a Prefab reference (located in `Assets/Project/Prefabs/`) and a quantity
  - Requires chopping (bool)
  - Requires cooking (bool)
  - Cooking time (seconds)
  - Order time limit (seconds)
- Notes:
  - Ensure the referenced ingredient Prefabs exist and can be recognized by the scene.
  - After editing, associate the Recipe with the `RecipeBoard` or relevant spawner and test in-scene that the workflow triggers correctly (chopping, cooking, plating, serving detection).
  - You can use the existing `Tomato Soup` recipe as a template.

Existing recipe:

#### Tomato Soup

- Recipe name: `Tomato Soup`
- Ingredient:
  - `Tomato` x1, requires chopping and cooking, cooking time 6 seconds
- Order time limit: 500 seconds

## Data Logging System

The Host automatically starts recording data after startup. Data is written to:

```text
VR_Recordings/
```

Main CSV file types:

```text
VRData_Wide_YYYYMMDD_HHMMSS.csv
EventLog_YYYYMMDD_HHMMSS.csv
PlayerStats_YYYYMMDD_HHMMSS.csv
```

Recorded data includes:

- Player head position and rotation
- Left hand position and rotation
- Right hand position and rotation
- Pickup events
- Chopping events
- Cooking events
- Serving events
- Completed order count
- Failed order count
- Error count
- Total play time

Related scripts:

- `HostDataManager.cs`
- `LocalVRDataReporter.cs`
- `NetworkEventReporter.cs`
- `PlayerAnalyticsData.cs`

Platform note: These Datalog files are recorded automatically when the Host starts; on macOS the interfaces used to view or export these records are only available in the Unity Editor (Play Mode), so standalone macOS builds cannot view these realtime data inside the application; on Windows both the Editor and built applications can typically access and view the generated record files.

## Input And Simulator Controls

Note:

- When using XR Device Simulator for debugging, enable the corresponding simulator input.
- When using a real VR device, disable the Simulator to avoid input conflicts with the headset and controllers.

### General Input

- `ESC`: Exit the application or stop Play Mode

### Network Connection

- `Start Host`: Start as Host
- `Start Client`: Connect as Client
- IP field: Enter the Host IP
- Port field: Default is `7788`

### Real VR Controller

The project uses XR Interaction Toolkit for VR grabbing and interaction. The following controls are based on Meta Quest Pro controllers.

Common interaction flow:

- Grab an ingredient
- Place the ingredient on the cutting board
- Use right-hand input to chop
- Put the chopped ingredient into the pot
- Plate the cooked food
- Deliver the plate to the serving zone

Real VR controller controls (Meta Quest Pro):

- `Left controller joystick`: Move the player forward, backward, left, and right.
- `Right controller joystick`: Control view direction.
- `Right Grip Trigger`: Grab and release objects. Keep holding it while moving an object.
- `Right Front Trigger`: Chop.
- `Right A`: Start the order timer and also Jump.

### XR Device Simulator Keyboard And Mouse Controls

The project includes the XR Interaction Toolkit `XR Device Simulator`, which can simulate the headset, controllers, or hands with keyboard and mouse when no real VR device is available.

Controls tested as working in the current project:

- `W` / `A` / `S` / `D`: Move on the horizontal plane
- `Q` / `E`: Move up and down
- Mouse movement: Rotate the current manipulation target
- `Space`: Hold to manipulate the right hand
- `T`: Toggle continuous left-hand manipulation
- `Y`: Toggle continuous right-hand manipulation
- `Escape`: Stop the current simulator manipulation
- `V`: Reset simulator pose
- `Space + G`: Right-hand Grip, used to grab or release
- `Space + B`: Right-hand Primary Button, used to jump
- `1`: Start the order timer
- `2`: Stop the order timer
- `Space + Left Mouse Button`: Chopping fallback

Note: XR Interaction Toolkit's Simulator assets contain additional default bindings, but those bindings depend on the current scene, Simulator mode, focused object, and project input configuration. If a key has no visible effect in the current scene, it should not be treated as a valid control for this project.

## Notes

- The current project directory is not a Git repository.
- Build output files, such as `.app`, `.exe`, and `Builds/`, are usually not recommended for version control.
- The project contains existing naming such as `Multipleplayer`; this README keeps the project's current naming.
- Multiplayer depends on a UDP port. The default port is `7788`.
- If Host startup fails, the port may already be in use.
- If a Client cannot connect to the Host, check the IP address, port, firewall, and LAN connection.
- The Host is responsible for data recording. Clients report VR poses and interaction events over the network.

## Project Size Overview

Current scan results:

- C# scripts: 113
- Prefabs: 370
- Unity scenes: 49
- Root `VR_Recordings` CSV files: 156
