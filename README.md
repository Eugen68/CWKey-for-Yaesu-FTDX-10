# CWKey-YO9VA

**[⬇ Download the latest CWKey-YO9VA for Windows](https://github.com/Eugen68/CWKey-for-Yaesu-FTDX-10/releases/latest)** · based on [CWKey by IZ0JNY](https://github.com/IZ0JNY/CWKey)

CWKey-YO9VA is YO9VA's version of CWKey, made for the **Yaesu FTDX10** with an SDR on the radio's RF tap: an **SDRplay RSP** (RSP1A, RSP1B, RSPdx…) or a **TRX-duo / Red Pitaya** on the network. It keeps everything CWKey does (DeepCW decoder, skimmer, keyer, Log4OM, DX cluster) and adds:

- **FTDX10 over USB CAT** (or OmniRig): frequency, mode, split, TX, keyer speed and pitch read from the radio; CW sent by the radio keyer (CAT) or by **DTR/RTS** on the Standard COM port, where **Esc stops at once**. With the radio keyer, Esc cancels what is still queued, but the FTDX10 finishes the piece it is already sending: there is no CAT command that stops it (tested: `TX0`, `KY0`, `KY5`, `KYA`, `BK0/BK1`).
- **SDRplay RSP opened directly** with the SDRplay API 3.07–3.15: no SDRuno and no virtual audio cable. The RSP **follows the FTDX10** by itself and keeps the radio's VFO away from the RSP's DC spike.
- **LNA and gain reduction per band**, changed live (**LNA − / +** next to OVL, no reconnect), and **auto LNA** (button **A**): one step up after frequent overload, back down after 5 minutes of quiet.
- **Skimmer list**: frequencies accurate to a few Hz; the frequency turns **green** when the radio is on the station (±15 Hz) and **yellow** within ±50 Hz; **right-click** a row to look up the callsign on **QRZ.com**.
- **Band strip and list work together**: hover a station mark on the band strip to see its frequency, callsign, country and last decoded text, and its row lights up in the list. Hover a row in the list and a **green triangle** under the strip points to that station. When the strip is zoomed in (mouse wheel), moving the mouse to the left or right edge scrolls it that way, and hovering a station that is off view scrolls to it, fast when far away and slowing down as it gets close.
- **Enhanced decoding engine** from CWK PRO 1.4 (IZ0JNY and JI0VIF): callsigns re-read from the DeepCW probabilities against the callsign database, with repeats added up; QRN and key clicks cleaned before DeepCW; weak signals read only by DeepCW enter the skimmer list; **Trust** button in the skimmer (on by default) to show only rows with a trusted callsign or readable text (see [Trust](#callsigns-and-the-trust-filter)).
- **Callsigns checked against the text**: split or misread callsigns are repaired from their repetitions, an unconfirmed one is shown with **?** and is not spotted, and the public **LoTW user list** recognises stations that are not in the contest database.
- **IQ output to other programs**: the SDR IQ goes to a virtual audio cable for CW Skimmer, HDSDR or SDR Console while CWKey uses the same SDR (see [SDR IQ OUT](#iq-output-to-cw-skimmer-hdsdr-sdr-iq-out)).
- **Skimmer extras**: the row callsign is the **run station** in split and pile-ups (right-click → **Block CALL** to keep your choice); rows stay put while a station is sending; **station journal** in `Documents\CWKey\Skimmer`; CPU and skimmer load in the skimmer bar with fewer DeepCW signals when the PC cannot keep up; your callsign **white on red**; peak hold on the band strip; richer row tooltip, **✕ Clear**, optional **CW segments only** filter.
- **Follow a station on the SDR**: right-click a skimmer row → its live text goes to the decode window while the radio stays where it is.
- **Sound from the SDR**: right-click a skimmer row → **Monitor** plays that station from the SDR (RSP or TRX-duo) on the PC sound card, without moving the radio; Follow and a QSY from the skimmer play it too. Filter 250 / 500 / 1000 Hz, AGC fast / medium / slow / off, volume and Mute in the decode bar; the **speaker** button next to Mute plays VFO A from the SDR. **NR** cleans the noise with the HamNoise neural network, strength 0–100 % (see [Noise reduction](#noise-reduction-with-hamnoise-nr)).
- **Pile Up on the FTDX10**: opens the split (VFO B 1 kHz up) and follows the 599s of the callers above the DX; **DX Alert** brings the station into view and blinks 3 times; right-click a callsign in the decode window → **Lookup on QRZ.com**.
- **TRX-duo / Red Pitaya** on the network (HPSDR) as the SDR on the RF tap instead of the RSP; CWKey starts its HPSDR application by itself, protocol 1 or 2. **DEC SDR** on the Decode bar decodes VFO A straight from the SDR with a 500 / 250 / 150 Hz filter (see [TRX-duo](#trx-duo--red-pitaya-on-the-rf-tap)).
- **IQ recording and playback**: **REC** records the RSP IQ to `Documents\CWKey\IQ`; a recorded WAV plays back through the skimmer, with pause.
- **Own TX in the decode window** in red (`[TX - hh:mm:ss] - text`), and the **callsign sent to Log4OM** (Remote Control, UDP 2241) on QSY from the skimmer.
- **DeepCW text after about 1 s** instead of 2 s (same error rate on the test bench); adjustable with `DeepCwDelaySeconds` in the settings file.
- **Sleep and wake-up**: the RSP is closed before Windows sleeps and reopened on wake-up; if the SDRplay API service crashed, CWKey restarts it.
- Version in the window title, its own installer and settings (`%APPDATA%\CWKey-YO9VA`), so it can live next to the original CWKey; the ⬆ button points to new CWKey-YO9VA versions.
- Errors that used to be swallowed (decoder, skimmer, key/PTT release, SDRplay) are written to the log once: `Documents\CWKey\cwkey-yo9va-log_*.txt`.

<p>
<img src="docs/images/skimmer.png" width="420" alt="Skimmer with the 599 arrows">
<img src="docs/images/decodifica.png" width="420" alt="Decoding on the pitch">
</p>

## Install

Windows 10/11, 64 bit. From [Releases](https://github.com/Eugen68/CWKey-for-Yaesu-FTDX-10/releases/latest):

- `CWKey-YO9VA-<version>-Setup.exe`: the installer. Windows warns that it is not signed: «More info» › «Run anyway».
- `CWKey-YO9VA-<version>-win-x64.zip`: unzip anywhere and run `CWKey.exe`.

Settings are kept across updates. For the RSP install the [SDRplay API](https://www.sdrplay.com/api/) (3.07 or newer; it also comes with SDRuno) and close SDRuno: the receiver can be opened by one program at a time.

Linux and macOS builds are only available from the [original CWKey](https://github.com/IZ0JNY/CWKey/releases/latest).

## Yaesu FTDX10 setup

- One USB cable between radio and PC: the FTDX10 shows up as two COM ports (CP2105: **Enhanced** and **Standard**) and a **USB Audio CODEC** sound card. In ⚙ › Radio choose «Yaesu FTDX10», the CAT port (Enhanced) and the same speed as the radio menu **CAT RATE**. The COM ports are listed by name and the Enhanced one is proposed for CAT.
- **OmniRig** (Windows): in ⚙ › Radio › CAT choose «OmniRig Rig1» or «Rig2» instead of a COM port. OmniRig keeps the radio port and shares it with CW Skimmer, SDRuno, the logger and CWKey. Frequency, mode, split, TX and pitch come from OmniRig; keyer speed, keyer memory and XIT go to the radio through OmniRig custom commands. DTR/RTS keying stays on the Standard port, which OmniRig does not use.
- Frequency, mode (CW-U/CW-L), split, TX, keyer speed (KS) and CW pitch (KP) are read every 200 ms; clicking the waterfall and XIT/split move VFO A and VFO B.
- Decoder audio from the radio's USB sound card; another card can be chosen in ⚙.
- CW transmission, either:
  - **DTR/RTS** on the Standard port (recommended): CWKey times the elements; **KEY** on DTR or RTS and **PTT** via CAT (TX1), on the other line of the same port, or none (break-in only), with the PTT → CW delay. On the radio, set the same lines in the USB port menus. Esc stops at once.
  - **radio keyer** via CAT: the text goes into the chosen keyer memory in 50-character pieces and is started with KY; the radio's break-in must be on. The memory's own message is read first and put back afterwards. Esc cannot stop a piece already started; touching the memory on the radio's screen does.
- **SDRplay direct**: in «SDR IQ» choose «SDRplay RSP direct». In ⚙: LNA, gain reduction, AGC, ppm correction and broadcast notches; LNA and gain are remembered per band. Test the receiver with `sunkey-cli rsp-test --freq 14040000`: it shows the values read from the API, samples per second, level and what the skimmer decodes.
- **Other SDRs on the RF tap**: the SDR program (HDSDR, SDR Console, SDR#…) sends stereo IQ into a virtual audio cable (VAC, VB-Cable), as for CW Skimmer. In ⚙ › Radio choose that card in «SDR IQ» and type the **SDR centre** (LO; 0 = same as VFO A if the SDR program follows the radio) and a correction in Hz.
- No spots on the radio's panorama. The same CAT should also work on the FTDX101D/MP and FT-710 (not tested).

## FTDX10 RF tap for the SDR

The FTDX10 does not send IQ to the PC, so the skimmer needs a second receiver: an SDR (here an SDRplay RSP1A) that listens to the same antenna as the radio. Two ways work:

- **A. Internal RF tap** (the one YO9VA uses): a small tap board fitted inside the FTDX10 takes the receive signal and brings it to a jack for the SDR. YO9VA uses the **hupRF Panoramic Adapter Tap board, PATV version (no low-pass filter)**, sold assembled by [SDR-Kits](https://www.sdr-kits.net/index.php?route=product/product&path=66_88_84&product_id=162); read hupRF's installation instructions for your radio before ordering. During transmission the board must cut or strongly attenuate its output, so the SDR never sees the transmitter. Fitting it means opening the radio: follow the kit's instructions, at your own risk, and keep in mind it may affect the warranty.

  The two connection points are on the **MAIN UNIT**, in the RX section (parts 3001–3999 in the FTDX10 service manual):

  | Point | Where | What it gives |
  |---|---|---|
  | **RF tap** | **J3001** (the «RX» input of the main unit), at the pad of **R3002** next to it | The receive signal after the radio's TX/RX switching, before the 6 dB / 12 dB attenuator relays (RL3001, RL3002) and the IPO relay (RL3003). Radio settings such as ATT and IPO do not change what the SDR gets. |
  | **Power** | The **RX8** line, at **FB3004** (sheet MAIN-5 of the service manual) | +8 V that is present **only in receive**. Powering the tap board from RX8 switches it off by itself whenever the radio transmits. |

  Use the service manual for the exact positions and check them on your own unit before soldering.
- **B. External RF sampler or T/R switch** on the antenna line: a box between the radio and the antenna that feeds the SDR in receive and disconnects or protects it when the radio transmits, usually switched by the radio's TX/linear control line. Nothing changes inside the radio.

Whichever you use:

- **Protect the SDR.** An SDR input takes only a few milliwatts; even a moment of the radio's transmit power on it will destroy it. Check that the tap or switch really mutes the SDR in TX before connecting the RSP, for example with a dummy load and low power first.
- **Set the level in CWKey, not in the tap.** In the Skimmer tab use **LNA − / +** next to OVL, or turn on **A** (auto LNA). If **OVL** lights up often, raise the LNA state or the gain reduction; strong stations or a tap with gain need more. CWKey remembers LNA and gain reduction per band.
- **Broadcast filters**: if strong AM broadcast stations get in, tick «SDRplay: broadcast notch» in ⚙ (RSP1A AM/FM/DAB filters).
- **Frequency check**: tune the radio to a station in the skimmer list. Its frequency turns **green** when the radio is within 15 Hz. If known stations always look off by the same amount, set «SDRplay: correction (ppm)» in ⚙: ppm = offset in Hz ÷ frequency in MHz.
- **One program at a time**: CWKey opens the RSP itself through the SDRplay API, so close SDRuno while CWKey runs. CWKey tunes the RSP to follow the FTDX10 and keeps the radio's VFO away from the RSP's DC spike.

## TRX-duo / Red Pitaya on the RF tap

Instead of the RSP, the RF tap of the FTDX10 can feed a **TRX-duo** (or any Red Pitaya with an HPSDR receiver application). CWKey talks to it over the network with the **HPSDR protocol**, so there is no SDR program, no virtual audio cable and no SDRplay API in between. Tested by YO9VA with a TRX-duo (125 MHz board) running the [red-pitaya-notes](https://github.com/fventuri/red-pitaya-notes) firmware.

**Connection**

- **Network**: an Ethernet cable from the TRX-duo to the PC, directly or through a switch. On a direct cable give the PC a fixed address in the same network as the TRX-duo (YO9VA: TRX-duo `192.168.1.100`, PC `192.168.1.1`).
- **RF**: the RF tap output goes to the TRX-duo receive input. The same rules as for the RSP apply: the tap must mute in TX (see [Protect the SDR](#ftdx10-rf-tap-for-the-sdr)).
- **In CWKey**: ⚙ › Radio › «SDR IQ (RF tap)» › «TRX-duo / Red Pitaya on the network (HPSDR)». In «HPSDR: address» type its IP or leave it empty: CWKey then searches every network card, a direct cable too. **Search** shows what answers.
- **Receive only**: CWKey never asks the TRX-duo to transmit.

**Protocol 1 and 2**

- The TRX-duo web menu has one application per protocol: «SDR receiver compatible with HPSDR» (protocol 1) and «SDR receiver compatible with HPSDR Protocol 2 (8 DDC)» (protocol 2). **CWKey starts the right one by itself** through the TRX-duo web page, at most once a minute, and waits for it to answer. There is no need to pick it from the menu.
- Next to the address: **Protocol: auto** (recommended, whichever the TRX-duo answers with), **Protocol 1** or **Protocol 2**. The device found shows «(P2)» for protocol 2.
- IQ at **48, 96 or 192 kHz** (protocol 1 also 384 kHz; protocol 2 stops at 192 kHz). Both protocols give the same signal to the skimmer; protocol 2 is the newer one, with separate ports for control and data.
- **Power-cycle rule**: after a protocol 2 application has been loaded, the TRX-duo firmware refuses to load any other application until the TRX-duo is switched off and on. If you then ask for protocol 1, CWKey keeps using protocol 2 and says so in the log, so the skimmer never loses its signal.
- **Windows firewall**: protocol 2 sends the IQ from a different port than the one CWKey talks to. CWKey opens the way for it by itself, with no firewall rule needed.
- The log (`Documents\CWKey\cwkey-yo9va-log_*.txt`) shows which device, protocol and IQ rate are in use, for example `HPSDR: TRX-duo / Red Pitaya 192.168.1.100 (P2) … protocol 2, IQ at 192 kHz`.

**Decoding from the SDR (DEC SDR)**

- **DEC SDR** on the Decode bar: the decoder listens to the VFO A frequency taken from the skimmer IQ instead of the FTDX10 USB sound card. The filter next to it sets the width: **500, 250 or 150 Hz**. It works with any SDR on the RF tap, the RSP too.
- The waterfall gets its own 2.4 kHz wide feed from the SDR, so it looks the same as with the radio's sound; the decoder band is marked by blue brackets at the edges.
- If the IQ stops for more than a second, the button turns **grey** and CWKey goes back to decoding from the radio until the IQ returns.
- During TX the SDR signal is faded out in 5 ms and stays muted for 300 ms after TX, both for the decoder and for the SDR sound in the speaker, so the own signal is not decoded and there are no clicks.

## IQ output to CW Skimmer, HDSDR… (SDR IQ OUT)

CWKey can pass on the IQ of its SDR, so a second program works from the same receiver.

- In ⚙ › Radio › «SDR IQ OUT» choose the **Input** side of a virtual audio cable (VAC, VB-Cable); in the other program choose the **Output** side of the same cable. Left is I, right is Q; «swapped» exchanges them if the frequencies are mirrored.
- In Windows set both sides of the cable to the skimmer bandwidth (for example 24 bit, 192000 Hz). If the cable runs at a lower rate, only the central part goes out. The output works while the skimmer is on.
- **IQ centre** (RSP direct and TRX-duo):
  - no tick: the SDR follows the radio, away from the DC line, and moves only when the VFO leaves the band;
  - **exactly on the VFO**: the centre is always the frequency shown by the radio;
  - **fixed**: the SDR stays on the frequency you type, as a fixed LO for the other program.

## Callsigns and the Trust filter

- **Confirmed or not**: a callsign is confirmed when the station sends it twice, or once after DE, CQ, TEST or DX if it is a known one. Until then it is shown with **?**, is not spotted, and a double-click does not put it in the callsign box.
- **Colours in the decode window**: orange for a callsign in the database or in the LoTW list, green for an unknown one that is repeated in the text. Click either to choose it.
- **LoTW user list**: downloaded from lotw.arrl.org (about 6 MB) into `Documents\CWKey` and checked again after 7 days. Stations active there in the last 10 years are recognised when read exactly as they are; the list is never used to guess or correct a callsign. It can be turned off in ⚙, next to «Callsign database».
- **Trust** hides rows with no confirmed callsign and no readable text; clearly read QSOs stay visible even without a callsign. The skimmer bar shows how many signals are hidden, and the tooltip of the button lists the strongest ones with the reason.

## Noise reduction with HamNoise (NR)

[HamNoise](https://github.com/e04/HamNoise) by e04 (the author of DeepCW, MIT licence) is a neural network that removes noise from amateur radio audio. CWKey includes **HamNoise v3.1 with its CW model** and runs it locally on the PC, with no internet and no cloud.

- **Where**: on the **sound from the SDR** (Monitor, Follow, a QSY from the skimmer). Turn on the SDR sound, then **NR** next to AGC in the decode bar.
- **Strength**: the slider next to NR (shown while NR is on) goes from **0 to 100 %**. 100 % is only the cleaned sound; lower values mix in the original sound, delayed to match, so there is no echo. Around 50–70 % sounds more natural and a very weak signal never disappears. Changes are smooth (50 ms).
- **What you hear**: the hiss and band noise go away and the CW keying stays clean, so weak stations are much easier to copy by ear.
- **What it does not touch**: the decoders always get the real signal; NR is only for listening.
- **Steady carriers** are removed too, so an unkeyed tone fades away. This is how the network works, not a fault.
- **Cost**: about 60 ms of extra delay and roughly half of one CPU core (measured on an i5-4590S). The sound is resampled 48 kHz → 9.6 kHz for the network and back, on its own thread. If the PC cannot keep up, CWKey drops blocks instead of building up delay and writes «NR: the PC cannot keep up, the sound skips» in the log.
- The log says `NR: HamNoise network ready` when NR starts. If the network cannot be loaded, NR switches itself off and the log says why.
- Technical: the network (`denoise.wasm`, from HamNoise commit `dba16b8`) is built into CWKey and run with [Wasmtime](https://wasmtime.dev/) (Apache 2.0).

## What CWKey does

- **DeepCW neural decoding** (the «narrow» model from [e04/deepcw-engine](https://github.com/e04/deepcw-engine), MIT licence, built in with ONNX Runtime): it looks only at 37 Hz around the signal and copes with noise, QSB and strong neighbours. Text shows in grey while DeepCW is still listening (updated every 250 ms) and turns white when it is sure. The classic decoder (immediate, measures the speed, adaptive dash/dot ratio and weight) can be chosen in ⚙.
- **Locks onto the signal nearest the pitch**, within ±70 Hz, not the strongest one, so a strong station next door does not steal the decoding. In receive the radio is not touched; **AFC** (off by default) moves VFO A to put the signal back on the pitch. Clicking a trace on the waterfall moves the radio to that signal.
- **Horizontal waterfall**: time runs to the right, letters appear under the marks that produced them. Wheel: waterfall speed (3–20 s); Ctrl + wheel: intensity; ☀ slider or Shift + wheel: white level of strong signals. Drag the border below the waterfall to resize it.
- **Large screens**: zoom the whole interface with Ctrl + «+», Ctrl + «−» and Ctrl + 0, or in ⚙ (100–250 %).
- **● Rec** saves the last minute of audio to a WAV (Documents › CWKey), to replay a hard case with `sunkey-cli deepcw file.wav`.
- **Skimmer** over the whole IQ band (48, 96 or 192 kHz): an FFT every 5 ms finds the signals above the noise and gives each one its own decoder. List with frequency, callsign, prefix, speed and text; double-click moves the radio to the signal and opens Decode with the text the skimmer already had. **The 48 strongest signals** (adjustable in ⚙) are also decoded with **DeepCW**, spread over the PC's cores.
- **599 function** for split pile-ups: where the skimmer decodes a 599 or 5NN it puts a **red arrow (last)** and an **orange arrow (previous)** on the band strip and in the list: that is where the DX is listening. Left-click on the strip: listen (VFO A); right-click: transmit frequency in split (VFO B).
- **CW macros**: 16 editable messages, F1–F8 and a second bank with **Shift + F1…F8**; variables `{MYCALL}` `{CALL}` `{RST}` `{NR}` `{NAME}`, joined abbreviations `|SK|` `|KN|`, `>` and `<` to raise or lower the speed by 2 WPM from that point (as in N1MM); a line to type by hand (Enter); **Esc** stops.
- **Log QSO** (button or Ctrl + Enter): the QSO goes to **Log4OM** via UDP with the WSJT-X protocol (same UDP inbound connection as for JTDX, port 2237) and is appended to `Documents\CWKey\cwkey.adi`. **✕ Clear** (or Ctrl + Del) empties the decode screen. **XIT** up to ±50 Hz for pile-ups. **PTT → CW delay** in ⚙, for amplifier and antenna relays. Sent characters scroll below in orange.
- **Small always-on-top window** (📌) with **adjustable transparency** (◐).
- **Callsigns on the waterfall**: decoded ones in green, **DX cluster** ones in light blue (◆). The cluster can come from Log4OM's internal cluster server (⚙ › DX cluster, default `127.0.0.1:7373`) or from any telnet DX cluster.
- **Callsign database**: put `SCP.DB` (or `MASTER.SCP`) next to the program, or choose the file in ⚙. The skimmer prefers known callsigns and fixes those wrong by a single dot or dash. **Double-click a callsign** in the decoded text: if its prefix is in `cty.dat` it goes to the callsign box and to Log4OM.
- **Frequency change**: turning the knob or changing band clears the decode screen; if you land on a signal the skimmer was following, its text comes back.
- **Spots to loggers**: Telnet server on `localhost:7300` in DX cluster format, for N1MM+, Log4OM, DXLab and the like.
- **Updates**: at start CWKey checks GitHub for a newer version and shows a green **⬆** button (can be turned off in ⚙ › Updates).

The original CWKey also works with SunSDR (TCI), FlexRadio 6000/8000 (SmartSDR API) and Icom IC-7610 / IC-7760: see the [English manual](docs/MANUAL.md).

## Performance

Skimmer speed, `sunkey-cli bench-skimmer` on one core of a 2.1 GHz Xeon (synthetic stations with noise, 14–44 WPM):

| IQ band | Stations | SNR (500 Hz) | Decoded | CPU |
|---|---|---|---|---|
| 48 kHz | 30 | 10 dB | 30 of 30 | 5 % of one core |
| 192 kHz | 150 | 10 dB | 150 of 150 | 4 % of one core |
| 192 kHz | 400 | 6 dB | 400 of 400 | 4.8 % of one core |

With DeepCW on 48 channels at 96 kHz, all 48 stations are decoded with the right callsign. On an i5-4590S this costs about 61 % of one core, spread over the cores, with DeepCW running every 0.5 s per channel.

Single-signal quality, `sunkey-cli bench-hard` (25 WPM, hand keying, character error rate, SNR in 500 Hz, DeepCW with a 1 s delay):

| Signal | Classic | DeepCW |
|---|---|---|
| SNR 3 dB | 4 % | 0 % |
| SNR 0 dB | 100 % | 0.6 % |
| SNR −3 dB | 100 % | 13 % |
| QSB of 20 dB | 84 % | 0 % |
| station 30 dB stronger at 150 Hz, soft keying | 97 % | 28 % |
| pitch wrong by 20 Hz | 2 % | 0 % |

Classic and DeepCW together use about 2.4 % of one core.

## Command-line tools

```
sunkey-cli decode recording.wav [--pitch 600]          decode a WAV file
sunkey-cli deepcw recording.wav [--pitch 600]          decode a WAV file with DeepCW
sunkey-cli synth test.wav "CQ DE YO9VA K" --wpm 25 --snr 6 --jitter 0.1
sunkey-cli simulate [--port 40001]                     fake TCI radio
sunkey-cli bench                                       classic decoder quality
sunkey-cli bench-hard [--guard 1.0]                    classic and DeepCW on hard signals
sunkey-cli bench-skimmer --rate 96000 --stations 48 --deep 48   skimmer speed
sunkey-cli bench-core [--n 60]                         callsign re-reading, old vs enhanced engine
sunkey-cli bench-load --stations 48                    CPU cost of the enhanced engine in the skimmer
sunkey-cli scp SCP.DB YO9VA K3LE                       test the callsign database
sunkey-cli calls "CQ DE II2ZME/7 UP" [--scp]           which callsign is the run station
sunkey-cli skim-wav IQ.wav [--trace]                   run the skimmer on a recorded IQ file
sunkey-cli rsp-test --freq 14040000                    test the SDRplay RSP
```

## Building

```
dotnet test                                              # over 400 tests, with simulated radios
dotnet publish src/HfSunSdr.App -c Release -r win-x64    # Windows build
```

GitHub Actions runs the tests on every push and builds the Windows installer and zip; a `v*` tag publishes them on the Releases page.

## References

- DeepCW by e04 (MIT): model and Python reference that the C# port comes from.
- HamNoise by e04 (MIT): the noise-reduction network behind the NR button, run with Wasmtime.
- SDRplay API 3.x: structures declared as in the official SDRplay headers; the library itself is not included.
- Part of the code comes from [IP-TRX-CTRL](https://github.com/ic8tem/IP-TRX-CTRL) by IC8TEM. Details in `THIRD-PARTY-NOTICES.txt`.

## Authors and licence

CWKey is developed by **IZ0JNY**, with **IC8TEM** (Costantino Cerrotta) as co-developer. CWKey-YO9VA changes by **YO9VA** (Eugen).

GNU General Public License v3.0 or later (file `LICENSE`). Copyright (C) 2026 IZ0JNY; parts Copyright (C) 2026 Costantino Cerrotta IC8TEM. Amateur radio use, without any warranty.

73 de YO9VA Eugen
