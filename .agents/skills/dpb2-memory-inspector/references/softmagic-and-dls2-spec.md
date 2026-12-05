# `SoftMagic.dll` Exports, `'SMB2'` Named Pipe & `'DLS2'` Shared-Memory Specification

## 1. Resolved `SoftMagic.dll` Export Table (`SHA-256: 848c0aa3...`)

| Export Name | Trampoline VA | `.data` Slot | Resolved Real VA | Subsystem Role |
| :--- | :--- | :--- | :--- | :--- |
| `initialize` | `0x18002f310` | `0x18018ffe8` | **`0x180036b50`** | DreamAuth `WinHTTP` session setup + JSON parser (`0x180019d50`) populating `0x18020d240` |
| `initialize_for_process` | `0x18002f320` | `0x180190020` | **`0x18002e5e0`** | Attaches `SoftMagic.dll` to target PoE2 `pid` |
| `deinitialize` | `0x18002f360` | `0x180190060` | **`0x18002ed60`** | Tears down active session and worker thread |
| `start_injection` | `0x18002f370` | `0x180190098` | **`0x180084850`** | Legacy process injection entry point -> calls `0x180005440` |
| `start_injection_v2` | `0x180030d00` | `0x1801900e8` | **`0x1800be310`** | Primary DPB2 injector -> spawns `'SMB2'` pipe worker `0x180005aa0` |
| `getMagicNumber` | `0x180031f30` | `0x1801901c0` | **`0x1800c7fc0`** | Modulo-23 challenge-response calculator |
| `ex_get_patch_offset` | `0x180032270` | `0x180190228` | **`0x180005160`** | Returns `int32_t` offset `0..6` from `std::vector<int32_t>` at `0x18020d240` |
| `ex_read_bytes` | `0x180032190` | `0x180190208` | **`0x180004f90`** | Direct `gs:[0x60]` PEB -> `ntdll!NtReadVirtualMemory` wrapper |
| `ex_read_the_game_data_bytes` | `0x1800321b0` | `0x180190210` | **`0x180004df0`** | Reads `80 B` (`0x50`) from `[dls2_base + 0x6f0]` |
| `ex_read_Loading_State_data_bytes` | `0x180032230` | `0x180190218` | **`0x180004eb0`** | Reads `368 B` (`0x170`) from `[dls2_base + 0x740]` |
| `ex_read_in_game_state_data_bytes` | `0x180032250` | `0x180190220` | **`0x180004ec0`** | Reads `552 B` (`0x228`) from `[dls2_base + 0x8b0]` |
| `ex_read_ingest_data_bytes` | `0x1800321d0` | `0x1801901f8` | **`0x180004ed0`** | Reads `2,504 B` (`0x9c8`) from `[dls2_base + 0xad8]` |
| `ex_read_server_data_bytes` | `0x180032210` | `0x180190200` | **`0x180004ef0`** | Reads `1,768 B` (`0x6e8`) from `[dls2_base + 0x14a0]` |

---

## 2. `'DLS2'` (`0x32534c44`) Shared Memory Layout (Base = `*0x18020d540`)

| Offset from Base | Size (Bytes) | Structure / Region | Description |
| :--- | ---: | :--- | :--- |
| **`+0x05E8`** | `8` (`0x08`) | `LeaseCapabilityWord` | Written by `SoftMagic.dll` via `WriteProcessMemory` during `'SMB2'` handshake (`0x180006c9f`) |
| **`+0x05F0`** | `8` (`0x08`) | `HandshakeStageOrError` | Written as `0x12` pre-lease, or error codes `0x6e000000fa` / `0x6700000010` / `0x65000000fa` |
| **`+0x06C0`** | `40` (`0x28`) | **`DLS2_Header`** | `+0x00`: `0x32534c44` (`'DLS2'`), `+0x04`: `Version=1`, `+0x08`: `SeqCounter` (even), `+0x10`: `TickCount64` (`<= 2500ms` delta), `+0x18`: `TargetPid` |
| **`+0x06F0`** | `80` (`0x50`) | `TheGame_Snapshot` | Read by `ex_read_the_game_data_bytes` |
| **`+0x0740`** | `368` (`0x170`) | `LoadingState_Snapshot` | Read by `ex_read_Loading_State_data_bytes` |
| **`+0x08B0`** | `552` (`0x228`) | `InGameState_Snapshot` | Read by `ex_read_in_game_state_data_bytes` |
| **`+0x0AD8`** | `2,504` (`0x9C8`) | `IngameData_Snapshot` | Read by `ex_read_ingest_data_bytes` |
| **`+0x14A0`** | `1,768` (`0x6E8`) | `ServerData_Snapshot` | Read by `ex_read_server_data_bytes` |

---

## 3. The 7 Dynamic Patch Offsets (`ex_get_patch_offset(0..6)` @ `0x18020d240`)

Populated at `0x180019d50`–`0x18001a104` from the DreamAuth server JSON response (`response_nonce == request_nonce + 10`):
- `Index 0`: `ServerDataOffset`
- `Index 1`: `RitualOffset`
- `Index 2`: `DelveOffset`
- `Index 3`: `WaypointOffset`
- `Index 4`: `IncursionOffset`
- `Index 5`: `BlightOffset`
- `Index 6`: `CommonDelta`
