# Pick-To-Light API

ASP.NET Core 10 Web API for Keyence KV PLC — 4-station pick-to-light system  
**Protocol: Keyence MC Protocol (Upper Link) over TCP port 8501**

---

## Project structure

```
PickToLightApi/
├── Models/
│   ├── PlcRegisterMap.cs     ← DM addresses from KV Studio ladder
│   └── Dtos.cs               ← Request/Response models
├── Services/
│   ├── PlcService.cs         ← MC Protocol TCP comms (raw TcpClient)
│   ├── PickToLightService.cs ← Business logic (light/confirm/reset)
│   └── PlcStateCache.cs      ← Thread-safe in-memory cache
├── Controllers/
│   └── StationController.cs  ← All REST endpoints
├── BackgroundServices/
│   └── PlcPollingService.cs  ← 500ms polling + auto-reconnect
├── Hubs/
│   └── PlcHub.cs             ← SignalR real-time push
├── Program.cs
└── appsettings.json          ← PLC IP and port here
```

---

## Setup

### 1. Set PLC connection in appsettings.json

```json
{
  "Plc": {
    "IpAddress": "172.29.7.179",
    "Port": "8501"
  }
}
```

### 2. Enable Upper Link (MC Protocol) in KV STUDIO

- Open KV STUDIO → Unit Editor → Select your Ethernet unit (e.g. KV-EP21V)
- Click the **Upper Link** tab
- Set **Enable = ON**
- Set **Port = 8501**
- Click **Transfer to PLC** to download the settings

### 3. Install packages and run

```bash
dotnet restore
dotnet run
```

### 4. Open Swagger

```
http://localhost:5000/swagger
```

---

## Why MC Protocol, not Modbus TCP?

Your KV PLC is configured to listen on **port 8501**, which is the Keyence **MC Protocol (Upper Link)** port.  
Modbus TCP uses **port 502** — a completely different protocol.  
This API uses raw TCP with ASCII MC Protocol commands:

| Operation                       | MC Protocol command sent |
| ------------------------------- | ------------------------ |
| Read 24 DM registers from DM201 | `RDS DM201 24\r`         |
| Write 1 to DM201 (LED ON)       | `WRS DM201 1 1\r`        |
| Write 2 to DM201 (LED OFF)      | `WRS DM201 1 2\r`        |
| Set MR5002 ON (reset S2)        | `ST MR5002\r`            |
| Reset MR5002 OFF                | `RS MR5002\r`            |

---

## PLC Register Map (from ladder)

**DM values:** `0` = Idle | `1` = InProcess (LED ON) | `2` = Done (LED OFF)

| Station | Box LED DM Range | TRQ DM Range  | Reset Coil |
| ------- | ---------------- | ------------- | ---------- |
| S1      | DM1 – DM24       | DM59 – DM64   | MR5001     |
| S2      | DM201 – DM224    | DM259 – DM264 | MR5002     |
| S3      | DM301 – DM324    | DM359 – DM364 | MR5003     |
| S4      | DM401 – DM424    | DM459 – DM464 | MR5004     |

**Box order (index 0–23):** A1, A2, A3, A4, A5, A6, A7, A8, B1 ... B8, C1 ... C8

---

## REST API Reference

| Method | Endpoint                    | Body                       | Description                 |
| ------ | --------------------------- | -------------------------- | --------------------------- |
| GET    | `/api/station/all`          | —                          | All 4 stations from cache   |
| GET    | `/api/station/{id}`         | —                          | One station from cache      |
| GET    | `/api/station/{id}/live`    | —                          | One station direct PLC read |
| GET    | `/api/station/health`       | —                          | PLC connection status       |
| POST   | `/api/station/light`        | `{"station":2,"box":"A1"}` | Light LED (DM=1)            |
| POST   | `/api/station/confirm`      | `{"station":2,"box":"A1"}` | Confirm done (DM=2)         |
| POST   | `/api/station/confirm-next` | `{"station":2,"box":"A1"}` | Confirm + auto-light next   |
| POST   | `/api/station/clear`        | `{"station":2,"box":"A1"}` | Clear to idle (DM=0)        |
| POST   | `/api/station/{id}/reset`   | —                          | Reset all boxes in station  |
| POST   | `/api/station/pushbutton`   | —                          | Send enter key (DM80=1)     |

---

## Testing with Swagger — Step by Step

### Opening Swagger

1. Run the project (`dotnet run`)
2. Open your browser and go to: **http://localhost:5000/swagger**
3. You will see the **Pick-To-Light API** page with all endpoints listed

---

### Step 1: Check PLC connection health first

Click **GET /api/station/health** → click **Try it out** → click **Execute**

**Expected response (PLC online):**

```json
{
  "plcOnline": true,
  "lastUpdate": "2026-04-25T10:00:00Z",
  "cacheReady": true,
  "timestamp": "2026-04-25T10:00:01Z"
}
```

If `plcOnline` is `false`, check your IP address and that Upper Link is enabled on the PLC.

---

### Step 2: Read all station status

Click **GET /api/station/all** → **Try it out** → **Execute**

**Expected response:**

```json
{
  "success": true,
  "message": "Success",
  "data": {
    "stations": [
      {
        "stationNo": 2,
        "overallStatus": "Idle",
        "allDone": false,
        "doneCount": 0,
        "totalBoxes": 24,
        "activeBox": null,
        "boxes": [
          {
            "box": "A1",
            "dmAddress": 201,
            "rawValue": 0,
            "status": "Idle",
            "ledOn": false
          },
          {
            "box": "A2",
            "dmAddress": 202,
            "rawValue": 0,
            "status": "Idle",
            "ledOn": false
          }
        ],
        "torques": [
          { "trqNo": 1, "dmAddress": 259, "rawValue": 0, "confirmed": false }
        ]
      }
    ],
    "plcOnline": true
  }
}
```

---

### Step 3: Light a box LED (simulate clicking Next)

Click **POST /api/station/light** → **Try it out**

In the **Request body** field, type:

```json
{
  "station": 2,
  "box": "A1"
}
```

Click **Execute**

**Expected response:**

```json
{
  "success": true,
  "message": "Success",
  "data": {
    "station": 2,
    "box": "A1",
    "led": "ON",
    "action": "LightBox"
  }
}
```

➡ At this point the **LED on Box A1 of Station 2 should physically light up** on the PLC.

---

### Step 4: Confirm box done (worker picked the part)

Click **POST /api/station/confirm** → **Try it out**

```json
{
  "station": 2,
  "box": "A1"
}
```

Click **Execute**

**Expected response:**

```json
{
  "success": true,
  "data": {
    "station": 2,
    "box": "A1",
    "led": "OFF",
    "status": "Done"
  }
}
```

➡ LED A1 turns off. DM201 = 2.

---

### Step 5: Confirm and auto-advance to next box

Click **POST /api/station/confirm-next** → **Try it out**

```json
{
  "station": 2,
  "box": "A1"
}
```

Click **Execute**

**Expected response:**

```json
{
  "success": true,
  "data": {
    "station": 2,
    "confirmed": "A1",
    "nextBox": "A2",
    "allDone": false
  }
}
```

➡ LED A1 turns off, LED A2 turns on automatically.

When the last box (C8) is confirmed, `nextBox` will be `null` and `allDone` will be `true`.

---

### Step 6: Reset an entire station

Click **POST /api/station/{id}/reset** → **Try it out**

In the **id** field type: `2`  
Click **Execute**

```json
{
  "success": true,
  "data": {
    "station": 2,
    "action": "Reset",
    "message": "Station 2 reset — all LEDs off"
  }
}
```

➡ All 24 box LEDs on Station 2 turn off. MR5002 is pulsed ON then OFF.

---

### Step 7: Read a single station live (direct PLC read, bypasses cache)

Click **GET /api/station/{id}/live** → **Try it out**  
Type `2` in the **id** field → **Execute**

Use this to verify the PLC state immediately after a write.

---

### Common Swagger tips

| Tip                   | Detail                                                      |
| --------------------- | ----------------------------------------------------------- |
| **Try it out** button | Must click this before you can edit fields or click Execute |
| **Response code 200** | Success                                                     |
| **Response code 503** | Cache not ready — PLC not connected yet, wait a few seconds |
| **Response code 502** | PLC write/read failed — check PLC connection                |
| **Response code 400** | Bad request — check station (1–4) and box (A1–C8) values    |
| **Lock icon**         | No auth needed for this API — ignore it                     |

---

## SignalR (real-time push to frontend)

```javascript
import * as signalR from "@microsoft/signalr";

const conn = new signalR.HubConnectionBuilder()
  .withUrl("http://localhost:5000/plchub")
  .withAutomaticReconnect()
  .build();

// Called every 500ms when PLC data updates
conn.on("StationUpdated", (status) => {
  console.log(`Station ${status.stationNo}:`, status.overallStatus);
  console.log("Active box:", status.activeBox);
  status.boxes.forEach((b) => console.log(b.box, b.status, b.ledOn));
});

conn.on("AllStations", (all) => {
  console.log("All stations:", all.stations);
});

await conn.start();
```
