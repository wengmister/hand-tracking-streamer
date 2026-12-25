# Connecting and Streaming Data from HTS

This document describes how Hand Tracking Streamer (HTS) streams hand and wrist data, and how to connect to it over UDP and TCP.

## Data format

HTS uses the OpenXR hand skeleton rig. Full details can be found in the [Meta documentation](https://developers.meta.com/horizon/documentation/unity/unity-handtracking-interactions/).


<img width="1999" height="951" alt="OXR Hand" src="https://github.com/user-attachments/assets/b964ca21-3cd6-44c7-b225-be503ed17a65" />


The full OpenXR hand skeleton has 29 joints, but many of them are static (palm, metacarpals, etc.) and are not streamed to save bandwidth. HTS sends the wrist plus 21 tracked joints per hand.

Tracked joint indices:

```text
[OpenXR index // streamed index: joint name]
1,  // 0: Wrist
2,  // 1: ThumbMetacarpal
3,  // 2: ThumbProximal
4,  // 3: ThumbDistal
5,  // 4: ThumbTip
7,  // 5: IndexProximal
8,  // 6: IndexIntermediate
9,  // 7: IndexDistal
10, // 8: IndexTip
12, // 9: MiddleProximal
13, // 10: MiddleIntermediate
14, // 11: MiddleDistal
15, // 12: MiddleTip
17, // 13: RingProximal
18, // 14: RingIntermediate
19, // 15: RingDistal
20, // 16: RingTip
22, // 17: LittleProximal
23, // 18: LittleIntermediate
24, // 19: LittleDistal
25  // 20: LittleTip
```

By default, tracked data are streamed as UTF‑8 CSV lines, with a leading label indicating side and type:

```text
Right wrist:, 0.2502, 1.0635, 0.2540, 0.194, -0.116, 0.094, -0.970
Right landmarks:, 0.0000, 0.0000, 0.0000, -0.0275, -0.0197, 0.0362, -0.0438, -0.0335, 0.0608, -0.0418, -0.0480, 0.0913, -0.0329, -0.0595, 0.1111, -0.0236, -0.0073, 0.0960, -0.0179, -0.0226, 0.1302, -0.0150, -0.0428, 0.1435, -0.0116, -0.0633, 0.1518, -0.0017, -0.0025, 0.0956, 0.0054, -0.0226, 0.1329, 0.0081, -0.0456, 0.1478, 0.0100, -0.0680, 0.1589, 0.0175, -0.0065, 0.0887, 0.0252, -0.0222, 0.1236, 0.0279, -0.0407, 0.1424, 0.0282, -0.0595, 0.1580, 0.0230, -0.0094, 0.0341, 0.0351, -0.0137, 0.0779, 0.0433, -0.0227, 0.1061, 0.0477, -0.0342, 0.1223
```

- `Right wrist:`: 7 floats → `x, y, z, qx, qy, qz, qw`.
- `Right landmarks:`: 63 floats → `[x, y, z] * 21` in the joint order listed above.

>[!IMPORTANT]
> Data streamed from HTS follows Unity's left-hand coordinate convention. For most applications, you will want to flip the incoming data's Y-axis for the right-hand coordinate convention.

### Telemetry formats

Choose a format next to the hand selector before pressing Start. The app saves
your choice on successful startup. Each session sends only the chosen format.

- **CSV** is the default for older receivers and text tools. Missing hands are silent.
- **CSV + loss** includes the existing `f` and `t` headers for every complete hand
  even with Debug Info off. A missing hand produces a separate record such as
  `Left lost:, 11, 72623859790382856` or `Right lost:, 12, 72623859800382856`.
  The two integers are the hand sequence and monotonic capture time in nanoseconds.
  Use a compatible SDK or handle these new lines explicitly.
- **HTSB v2** includes confidence, sequence, capture time and loss status in binary.

Both opt-in formats report loss on transition and about every 250 ms while
missing, including after a 250 ms hand callback timeout. Silence still needs a
receiver timeout. No mode negotiates capabilities with the host.

#### HTSB v2 layout

A UDP datagram contains one record. TCP carries consecutive records on one connection.
Read the 24-byte header and exactly the declared payload size. Validate version, type,
flags and size before allocating. A read may contain partial or multiple records.
The header uses little-endian fields without padding, Python `struct.Struct("<4sBBHIIQ")`.

| Offset | Type | Meaning |
| --- | --- | --- |
| 0 | 4 bytes | ASCII `HTSB` |
| 4 | uint8 | Version 2 |
| 5 | uint8 | 1 left hand, 2 right hand, 3 head, 4 upper body |
| 6 | uint16 | Bit 0 tracked, bit 1 wrist, bit 2 landmarks, bit 3 high confidence. Other bits reserved. |
| 8 | uint32 | Payload bytes, excluding header |
| 12 | uint32 | Independent per-source sequence, wraps at 2^32 |
| 16 | uint64 | Monotonic capture time in ns at the Unity sample read or loss observation |

Capture time is sampled on the Quest before serialization and queueing. It is
not a camera exposure timestamp or synchronized with the host. Sequence and
time are always present in binary, independent of the HUD. CSV preserves the
optional `f` and `t` headers when Debug Info is enabled.

| Record | Flags | Payload bytes | Payload in order |
| --- | --- | ---: | --- |
| Hand | 7 or 15 | 280 | Wrist pose and 21 wrist-relative XYZ positions in the order above |
| Lost hand | 0 | 0 | No coordinates. Same hand type and sequence counter |
| Head | 1 | 28 | Head pose |
| Body | 0, 1 or 9 | 220 | uint32 valid-joint mask and 18 XYZ positions |

Positions are float32 meters in Unity axes. Poses contain a world position
followed by quaternion `qx qy qz qw`. A lost or incomplete hand emits a status
using the same sequence counter as tracked samples. Confidence comes from Meta's `IsHighConfidence`. The head has
no confidence field. Treat silence separately with a receiver-side timeout.
For robot control, invalidate stale targets and require your own conditions for
resuming motion after loss or reconnect.

#### Optional upper-body capture

On a scene configured for Meta body tracking and the required permission, add
`BodyPoseStreamer` and assign an Interaction SDK `IBody` component to **Body Source**.
Leave the component out to keep body tracking off. The default scene requests no
new permissions. Binary mode sends a separate 244-byte record at up to 30 Hz.
Indices follow Meta `BodyJointId` 0 through 17, from Root through RightHandWristTwist.
Coordinates use the provider's world space. Bit i in the mask marks position i
as valid. Unavailable points are zero-filled and the SDK returns None. All-zero
mask means no valid body sample. No body data is included in hand packets.

#### Delivery behavior

A worker owns the socket and keeps only the newest pending sample per source.
It discards pending data older than 250 ms. TCP requests a 4 KiB send buffer to
limit backlog. The OS can adjust this size and deliver buffered data late.
Check sample freshness at the receiver. Sequence gaps are possible even over TCP.

TCP must stay open for one second before the menu hides or retry delays reset.
After three failed startup attempts the menu shows an error. Press Start while
connecting to cancel. Once established, a dropped connection retries until you
stop streaming. Delays start at 250 ms and double up to four seconds. An open
socket does not confirm that a receiver is processing samples. Video failures
leave telemetry running.

## UDP connection

HTS can stream data via **wireless** UDP to a host on the same network as the Quest headset.

- Default target: `255.255.255.255:9000` (broadcast).
- You can change the target IP and port from the in‑game/network configuration menu.

>[!IMPORTANT] 
>Network Performance Notice UDP streaming depends heavily on your local network conditions. Specifically, Wi-Fi networks with high DTIM intervals may cause message batching (latency spikes) due to headset power-saving features (see Issue [#4](https://github.com/wengmister/hand-tracking-streamer/issues/4)).    
>For the more reliable performance, consider using the wired/wireless TCP connection.

## TCP connection - Wired

HTS can stream data via **wired** TCP using ADB. Connect your Quest to your machine with a data‑capable USB‑C cable.

Use `127.0.0.1:8000` via ADB reverse loopback. Wired mode allows Start without Wi-Fi. The app cannot suppress an OS Wi-Fi prompt before launch.

>[!NOTE]
> TCP streaming over USB generally provides the most consistent and reliable performance. In practice, HTS over TCP tops out at around 70 Hz Quest hand tracking frequency.

Set up the TCP reverse mapping before starting streaming from the HTS app:

```bash
adb reverse tcp:8000 tcp:8000
```

You can verify that the reverse rule is active with:

```bash
adb reverse --list
```

## TCP connection - Wireless

HTS can also stream data via **Wireless** TCP to a host on the same network as the Quest headset.

Wireless TCP uses port **8000**. For manual setup, enter the PC's LAN IPv4
address. Start a CSV listener on a trusted network with

```bash
python scripts/sockets.py --protocol tcp --wireless --discover
```

The listener defaults to localhost for USB. `--wireless` binds all IPv4
interfaces. To restrict it to one LAN interface, omit both options and pass
`--host <PC-LAN-IP>`. Only enable discovery on a trusted LAN. You can also use
`python scripts/visualizer.py --protocol tcp --discover --show-fingers` with CSV.

For a custom receiver or the binary SDK, run `python scripts/discovery.py --port 8000`
alongside the TCP listener on the same PC. It advertises the listener, without
opening a telemetry socket itself.

Select TCP Wireless on the Quest and leave the address empty. The app broadcasts
a nonce on UDP 39090 and fills in the first matching responder's source address
and advertised port. Verify the address and press Start. This is unauthenticated.
Use manual entry if your firewall, access point or VPN blocks local broadcasts.
Clear a saved address to look for a different host.

## Releases and tests

Keep signed APKs outside source control. Attach the built APK as
`hand_tracking_streamer.apk` when creating the GitHub Release, for example
`gh release create <tag> hand_tracking_streamer.apk --target <commit> --notes-file <notes>`.
Previous release assets and Git history remain intact.

Run `dotnet run --project tests/contract -- samples`, then
`python tests/check_contract.py samples` with the SDK source directory on
`PYTHONPATH`. The tests compile the production C# codecs and sender against
field-only stand-ins for Unity types. CI checks CSV against the SDK and binary
against the byte layout. A separate Mono job exercises the socket sender.
The workflow pins the companion SDK commit for v2 interoperability.
Set the repository variable `HTS_SDK_REF` to test a different SDK ref.
Run `python -m unittest discover -s tests` for the discovery checks.

## Troubleshooting

1. Have you enabled "Allow USB connection" on your Meta Quest?
   - Verify with `adb devices`. You should see your headset listed.
2. Make sure your firewall allows inbound traffic on the UDP/TCP port you are using.


