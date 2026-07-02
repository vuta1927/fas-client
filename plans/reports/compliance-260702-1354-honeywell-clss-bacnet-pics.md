# Compliance Report — Code vs Honeywell CLSS Gateway BACnet PICS

**Doc:** HON-CGW-MBB Installation & Users' Manual, P/N LS10248-000HW-E Rev.H (Jan 2023), Section 8 (BACnet), PICS Protocol Rev 14.
**Target:** `src/FasBacnetTester` — read-only BACnet fire-alarm client.
**Date:** 2026-07-02.

## Verdict
Core alarm-parsing logic **is compliant** with the gateway PICS after fixes below. One **networking assumption was wrong** (FDR to gateway) and is corrected.

## Object model (matches partner YABE + PICS instance equations)
Panel = NOTIFIER-style **Standard Addressing** (Node×15000). Verified instances:
- Detectors D001–D006 = LSP 15000–15005 = `15000 + ((Loop-1)×1000)+(Addr-1)`. ✓
- Modules M001/M003 = BO 15300/15302; M002/M004 = LSP 15301/15303 = `+(Addr+299)`. ✓
- Generic points = `+14200+addr`: MASTER ALARM 1/2 = MSV 29304/29305, Aux Relay 1/2 = MSV 29307/29308, PMB1–5 = LSP 29201–29205. ✓
- Notification Class: INPUTNOTIFY=1, OUTPUTNOTIFY=2, ZONENOTIFY=3. ✓
Code reads Object_List (does not compute instances) → naturally correct. Monitorable filter covers LSP/LSZ/MSI/MSO/MSV/BI/BO/BV. ✓

## Present_Value mapping — PICS vs code

### Life Safety Point/Zone (PICS p.128) — COMPLIANT (fixed)
Gateway emits ONLY: 0 Quiet=Normal, 1 PreAlarm, 2 Alarm, 3 Fault, 7 Active, 22 Supervisory.
- Was: alarm set had ASHRAE superset {2,5,9,12,15,20,21} (harmless dead codes) + supervisory {22,23}.
- Now: exact PICS map (2→Alarm, 1→PreAlarm, 3→Fault, 22→Supervisory, 7→Active, else Normal).

### Multi-State (PICS p.131) — COMPLIANT (improved)
Two encodings coexist:
- Special MSVs (MASTER ALARM) carry own `Alarm_Values={3}`, `Fault_Values={2,4}` — DIFFERENT from generic table. Reading these props is the ONLY correct method; hardcoding would be WRONG. Code already reads+caches them at discovery. ✓
- Generic table: 1=Normal, 2=Alarm, 3=Fault, 4=Disabled.
- Fix: added generic-table fallback for MSVs with no Alarm/Fault tables (previously returned `Unknown` → lost alarms).

### Binary Output / Binary Value (PICS p.133-134) — FIXED
PICS: active(1) = "Non-Fire Activation" / "Activation" = an output/relay firing, NOT a fire alarm.
- Was: active→`Alarm` (false alarm risk).
- Now: active→`Active`. Binary Input (not used by gateway) kept defensive active→Alarm.

### Event_State (PICS p.129) — COMPLIANT
0 Normal / 1 Fault / 2 OffNormal. Code uses Event_State as safety-net: es=1→Fault, es≠0→Alarm when PV inconclusive. ✓

## Networking — CORRECTED assumption
**PICS B.10.2 (p.135): gateway is NOT a BBMD and "BBMD support registrations by Foreign Devices = No".**
- Prior approach (register our client as Foreign Device with gateway 192.168.1.242) **cannot work** — gateway ignores FDR.
- Gateway CAN itself be a Foreign Device to an *external* BBMD (Table 8.4), but that is partner-side config.
- Ports 47808–47823 UDP; NAT + HTTP proxy NOT supported (p.115).
- Fix: `bbmdAddress` cleared (FDR-to-gateway disabled); TTL default set to 30s (PICS max). Exclusive-port 47808 kept (correct). Static-device unicast reads kept — the right cross-subnet mechanism when L3 routing is bidirectional.

### Root cause of "0 devices / no reply"
Client 172.20.35.11 ↔ panel 192.168.1.242 = different subnets; tcpdump showed egress only, zero return = **L3 routing/firewall**, not BACnet. Real fixes (in order):
1. Put client on panel subnet 192.168.1.x (simplest, matches working YABE host).
2. Deploy a real BBMD on 192.168.1.x, set `bbmdAddress` to it (client FDR + broadcast discovery).
3. Fix bidirectional routing/ACL between VLANs → static-device unicast reads then work.

## Files changed
- `Services/AlarmInterpreter.cs` — LSP exact PICS map; MSV generic fallback; Binary→Active.
- `appsettings.json` — `bbmdAddress:""`, `foreignDeviceTtlSeconds:30`.

## Unresolved questions
1. Is there a real BBMD on the fire subnet (192.168.1.x)? IP? (decides cross-subnet path)
2. Can the client host be placed on 192.168.1.x, or is cross-subnet mandatory?
3. Confirm Notification Type configured on gateway = Life Safety (YABE showed LSP for detectors) — affects whether detectors ever appear as MSV instead.
4. Are Analog objects (detector %/drift, Direct Reading REAL) needed? Currently returned as Unknown (not alarm state).
