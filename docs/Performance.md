# Image Editor 1.0.0 performance

20 December 2026 · Release x64 · Measurement report

[Acceptance results](Validation.md) · [Benchmark samples](Results/Benchmarks.json) · [Procedure](Testing.md) · [Original targets](Specification.md#113-proposed-benchmark-targets)

Windows met **9 of 10** targets with GPU rendering and **9 of 10** with software rendering. Across nine Linux guest configurations, 80 of 90 measurements met the same targets. Pan and zoom missed the frame target in 11 of 11 sessions. **Bold values** in the main tables identify every miss. The targets remain unchanged.

The 11 runs included 330 launches, 220 timed 12 MP JPEG exports, 11 separate 48 MP exports and 2,651 moving frame intervals. The tables give the 95th percentile (p95) where the sample count permits it.

## What was measured

Windows ran on a laptop with an Intel Core i7-1355U, 12 logical processors, Iris Xe graphics, driver 32.0.101.7088, 23.7 GiB usable memory, NVMe SSD and Windows 11 Enterprise 25H2 build 26200.9974. The default backend reported a Skia GPU context. The second run forced software rendering. An isolated non-input desktop used the host's 1920 × 1080 display at 100% scaling, reported as 59 Hz. The earlier precompilation trials used 100%. The preceding build was measured at 125%.

The Linux runs used four virtual CPUs, 4 or 8 GiB of guest RAM and RAM-backed storage under QEMU with WHPX on the same host. The editor used the X11 backend in every GNOME session. X11 ran on Xvfb and XWayland ran under nested Mutter on Xvfb. The remote case used a Debian TigerVNC server, an independent read-only GTK viewer and a private guest socket. These 1440 × 900 sessions ran at 100% scaling with software rendering. The guest had no network device or SDK. The [validation log](Validation.md#systems-and-test-boundaries) identifies the distribution and compositor builds.

These results describe the available laptop and virtual desktops. Physical 4 GiB and 8 GiB Windows systems, physical Linux GPU and SSD performance and exact 60 Hz scanout are unverified. Guest RAM-backed file timings cannot predict a physical disk's performance. No threshold was revised.

## Downloads

| File | Download | Expanded app payload | Limit |
| --- | ---: | ---: | --- |
| Windows setup | 40.52 MiB | 121.15 MiB | Pass |
| Linux AppImage | 46.68 MiB | 118.36 MiB | Pass |
| Linux DEB | 49.93 MiB | 118.36 MiB | Pass |
| Linux RPM | 36.83 MiB | 118.36 MiB | Pass |
| Linux tar.gz | 49.91 MiB | 118.36 MiB | Pass |
| Windows ZIP (local build) | 52.06 MiB | 121.15 MiB | Pass |

The [release checksums](SHA256SUMS.txt) cover all five public downloads. Each is below the 100 MiB limit. The Windows ZIP is also available to build locally. Both Windows packages contain the same 237 application files. The [AppImage](Results/AppImage.json), [DEB](Results/DebianPackage.json) and [RPM](Results/RpmPackage.json) contain the same 238 application files as the Linux archive. The expanded size counts these files, including the .NET runtime, fonts and notices. It excludes packaging tools, shortcuts, desktop registration and system dependencies. The timings below use the original application builds. They do not measure the time it takes to mount or extract the AppImage.

## Timing against the initial targets

Values are p95 in milliseconds. Bold numbers exceed the goal in the column heading. Linux uses virtual displays and software rendering. The remote case includes an active read-only VNC viewer.

| Session | Launch ≤ 2,000 | First ≤ 1,500 | Interactive ≤ 100 | Settled ≤ 300 | JPEG ≤ 3,000 |
| --- | ---: | ---: | ---: | ---: | ---: |
| Windows GPU | 1142.8 | 219.8 | 38.5 | 138.6 | 1292.4 |
| Windows CPU | 1662.0 | 209.3 | 48.7 | 139.0 | 953.9 |
| Debian X11 · 4 GiB | 1248.7 | 291.5 | 53.4 | 199.2 | 1263.9 |
| Debian X11 · 8 GiB | 1408.7 | 208.8 | 86.5 | 211.8 | 1183.1 |
| Debian XWayland · 4 GiB | 1284.4 | 286.4 | 87.9 | 239.9 | 1468.7 |
| Debian XWayland · 8 GiB | 983.4 | 207.8 | 71.6 | 203.7 | 1313.3 |
| Ubuntu X11 · 4 GiB | 1177.8 | 130.1 | 44.7 | 188.0 | 1329.4 |
| Ubuntu X11 · 8 GiB | 1027.6 | 126.5 | 54.3 | 233.7 | 1102.1 |
| Ubuntu XWayland · 4 GiB | 1101.2 | 177.8 | **134.3** | 286.8 | 1550.1 |
| Ubuntu XWayland · 8 GiB | 767.4 | 188.2 | 91.6 | 266.8 | 1118.4 |
| Debian VNC · 4 GiB | 864.9 | 296.6 | 94.4 | 240.2 | 1229.6 |

## Memory and idle CPU

Memory is in MiB. The 12 MP and 48 MP columns give the peak through the JPEG runs. The remaining tests record their own cumulative peaks. Bold numbers exceed the target.

| Session | Idle start | Idle end ≤ 180 | CPU < 1% | 12 MP ≤ 400 | 48 MP ≤ 750 |
| --- | ---: | ---: | ---: | ---: | ---: |
| Windows GPU | 162.0 | 162.9 | 0.0239% | 356.4 | 555.3 |
| Windows CPU | 90.9 | 91.7 | 0.0325% | 235.4 | 449.9 |
| Debian X11 · 4 GiB | 116.4 | 117.5 | 0.0850% | 254.8 | 476.8 |
| Debian X11 · 8 GiB | 116.4 | 117.9 | 0.0677% | 254.8 | 476.8 |
| Debian XWayland · 4 GiB | 116.6 | 118.0 | 0.0749% | 253.4 | 477.2 |
| Debian XWayland · 8 GiB | 116.5 | 117.9 | 0.0649% | 253.4 | 476.6 |
| Ubuntu X11 · 4 GiB | 116.4 | 117.9 | 0.0883% | 257.4 | 476.8 |
| Ubuntu X11 · 8 GiB | 115.8 | 117.3 | 0.0611% | 251.9 | 477.0 |
| Ubuntu XWayland · 4 GiB | 115.5 | 117.1 | 0.0915% | 253.0 | 477.6 |
| Ubuntu XWayland · 8 GiB | 116.1 | 117.6 | 0.0356% | 252.8 | 477.1 |
| Debian VNC · 4 GiB | 116.4 | 117.9 | 0.0332% | 252.9 | 477.2 |

## Pan and zoom

The goal is at least 95% of intervals within 16.7 ms on the reference display. The second and third columns compare the callback intervals with and without movement. Time columns are p95 milliseconds. The UI and render-thread times measure work at different points in the same frame.

| Session | Moving ≤ 16.7 ms | Still ≤ 16.7 ms | Moving interval | Still interval | UI submit | Render thread | Render interval |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| Windows GPU | **45.64%** | 29.88% | 33.19 | 35.62 | 1.49 | 38.09 | 30.13 |
| Windows CPU | **43.98%** | 26.14% | 31.30 | 34.37 | 0.95 | 37.62 | 32.13 |
| Debian X11 · 4 GiB | **33.61%** | 24.07% | 35.71 | 17.93 | 2.12 | 46.27 | 36.34 |
| Debian X11 · 8 GiB | **74.69%** | 14.11% | 21.91 | 18.63 | 1.36 | 27.42 | 21.90 |
| Debian XWayland · 4 GiB | **66.39%** | 19.50% | 20.65 | 18.66 | 0.87 | 25.97 | 21.89 |
| Debian XWayland · 8 GiB | **68.88%** | 18.26% | 20.44 | 17.67 | 1.07 | 26.00 | 21.56 |
| Ubuntu X11 · 4 GiB | **70.12%** | 15.35% | 21.36 | 18.84 | 1.82 | 26.56 | 22.59 |
| Ubuntu X11 · 8 GiB | **57.68%** | 11.20% | 22.22 | 19.09 | 0.58 | 29.11 | 24.09 |
| Ubuntu XWayland · 4 GiB | **63.90%** | 22.82% | 21.57 | 17.84 | 1.81 | 25.88 | 21.41 |
| Ubuntu XWayland · 8 GiB | **64.73%** | 19.50% | 19.69 | 17.72 | 1.32 | 23.67 | 19.82 |
| Debian VNC · 4 GiB | **16.18%** | 20.75% | 80.89 | 17.92 | 3.00 | 87.41 | 77.91 |

## Single output observations

Times are milliseconds. The crop is 2,000 × 1,500 at native size. The peak after PNG includes the earlier 12 MP JPEG exports. The overall peak in the next table also includes the crop. The separate 48 MP run uses an 8,000 × 6,000 source.

| Session | 12 MP PNG | Peak after PNG, MiB | 3 MP crop JPEG | 48 MP first | 48 MP JPEG |
| --- | ---: | ---: | ---: | ---: | ---: |
| Windows GPU | 6107.5 | 356.4 | 454.1 | 221.1 | 2713.1 |
| Windows CPU | 5879.8 | 235.4 | 459.6 | 201.9 | 2432.7 |
| Debian X11 · 4 GiB | 5782.8 | 254.8 | 405.0 | 370.6 | 4983.8 |
| Debian X11 · 8 GiB | 4974.8 | 254.8 | 355.7 | 352.9 | 4537.3 |
| Debian XWayland · 4 GiB | 5194.8 | 253.4 | 365.7 | 408.7 | 4476.9 |
| Debian XWayland · 8 GiB | 5275.1 | 253.4 | 420.7 | 396.9 | 4505.0 |
| Ubuntu X11 · 4 GiB | 4735.7 | 257.4 | 361.5 | 324.0 | 4723.0 |
| Ubuntu X11 · 8 GiB | 4572.5 | 251.9 | 342.8 | 359.6 | 4305.9 |
| Ubuntu XWayland · 4 GiB | 3273.3 | 253.0 | 267.5 | 394.5 | 3530.9 |
| Ubuntu XWayland · 8 GiB | 3298.5 | 252.8 | 282.7 | 427.3 | 4176.9 |
| Debian VNC · 4 GiB | 4890.4 | 252.9 | 356.0 | 388.5 | 4786.6 |

## Repeated use

Each run made ten complete 12 MP open, edit, export, undo and close cycles. Memory is in MiB. The peak includes the preceding tests in the same process. Cached pixels are checked after every close.

| Session | Cycles | First close | Last close | Overall peak | Cached pixels after close |
| --- | ---: | ---: | ---: | ---: | ---: |
| Windows GPU | 10.0 | 273.8 | 272.4 | 364.6 | 0.0 |
| Windows CPU | 10.0 | 141.9 | 156.1 | 238.7 | 0.0 |
| Debian X11 · 4 GiB | 10.0 | 175.2 | 182.9 | 260.0 | 0.0 |
| Debian X11 · 8 GiB | 10.0 | 174.2 | 184.7 | 259.7 | 0.0 |
| Debian XWayland · 4 GiB | 10.0 | 172.4 | 183.0 | 259.6 | 0.0 |
| Debian XWayland · 8 GiB | 10.0 | 174.0 | 178.5 | 260.0 | 0.0 |
| Ubuntu X11 · 4 GiB | 10.0 | 174.3 | 183.3 | 259.3 | 0.0 |
| Ubuntu X11 · 8 GiB | 10.0 | 176.1 | 183.8 | 259.3 | 0.0 |
| Ubuntu XWayland · 4 GiB | 10.0 | 174.3 | 184.1 | 258.7 | 0.0 |
| Ubuntu XWayland · 8 GiB | 10.0 | 171.9 | 179.9 | 259.1 | 0.0 |
| Debian VNC · 4 GiB | 10.0 | 174.1 | 181.7 | 259.2 | 0.0 |

## Findings

On Windows with GPU rendering, startup took 1143 ms at p95. The slowest of the 30 launches took 1165 ms. The 12 MP quality-90 JPEG p95 was 1292 ms. The peak through JPEG export was 356.4 MiB for 12 MP and 555.3 MiB for 48 MP.

The 4 GiB Ubuntu XWayland session missed the interactive adjustment goal. These measurements are included in the primary results. Activity on the shared host varied.

On the GPU, 110 of 241 moving intervals were within 16.7 ms. The Windows software path met the same bound for 106 intervals. With software rendering, the p95 interval between moving frames was 31.3 ms. The stationary version of that loop took 34.4 ms at p95. The measured time to submit the moving image on the UI thread was 0.95 ms.

Across the eight local Linux configurations, startup took 767–1409 ms at p95. The 12 MP source reached its first preview in 126–291 ms, the interactive preview in 45–134 ms and the settled preview in 188–287 ms at p95. The 12 MP JPEG p95 was 1102–1550 ms. The separate 48 MP exports peaked at 476.6–477.6 MiB.

In those local sessions, 33.61–74.69% of moving frame intervals fell within 16.7 ms. The same loop without motion delivered 11.20–24.07%. Submitting the moving canvas draw took 0.58–2.12 ms at p95. The measurements include scheduling by the guest and host, software rendering and the virtual display. They leave the 60 Hz hardware test open.

On the 4 GiB remote desktop, a separate VNC client observed 305 changes to the application area during the 12 MP test and 11 during the 48 MP test. The guest recorded 16.18% of moving intervals within 16.7 ms. These intervals were recorded inside the editor. The observer verifies visible updates, without measuring network latency or the frame rate at the client.

### Windows frame comparison

The main two Windows results above include startup, 20 opens and 20 preview changes. A [separate comparison](Results/FrameProfile.json) used 25 new processes on the same laptop. Every process opened the same 12 MP image, changed its brightness twice and followed a fixed sequence of 241 stationary and 241 moving intervals after warmup. Each setting ran five times, once in each position within a set of five. The [comparison driver](../tests/Windows/frame_profile.py) retains every sample. These observations are excluded from the primary timing totals.

The comparison requested the Windows presentation modes below. Default lets the system select graphics acceleration. Software requests CPU rendering. The test observed 20 GPU and 5 CPU contexts. Across runs, average host CPU varied from 14.5% to 93.5%. The laptop reported a 59 Hz display and the editor ran on an isolated desktop. The experiment measures callback and drawing times, without measuring physical display scanout.

The table shows medians of the five per-run results. Host CPU is the mean over the whole process for each run. Moving and Stationary give the share of intervals within 16.7 ms. Interval is the moving callback p95. Draw measures UI submission and Render ends when the render thread reaches the marker. Both are p95 measurements from the start of a moving frame, so their durations overlap.

| Presentation mode | Cache MiB | Rendering | Host CPU | Moving | Stationary | Interval ms | Draw ms | Render ms |
| --- | ---: | --- | ---: | ---: | ---: | ---: | ---: | ---: |
| LowLatencyDxgiSwapChain | 16 | Default | 20.4% | 55.19% | 29.05% | 17.39 | 1.49 | 25.17 |
| LowLatencyDxgiSwapChain | 32 | Default | 20.5% | 54.36% | 31.54% | 17.19 | 1.45 | 18.68 |
| DirectComposition | 16 | Default | 25.8% | 43.15% | 27.39% | 32.42 | 1.44 | 38.06 |
| RedirectionSurface | 16 | Default | 21.9% | 40.66% | 31.12% | 31.68 | 1.33 | 36.72 |
| RedirectionSurface | 16 | Software | 46.9% | 38.59% | 32.78% | 31.23 | 1.42 | 36.28 |

None of the 25 trials reached the 95% target with the image moving or still. During motion, the share of on-time intervals ranged from 21.58% to 60.17%. Host activity and scheduling varied across trials. A physical 60 Hz display test remains open.

The editor’s preferred Windows mode, LowLatencyDxgiSwapChain with a 16 MiB cache, had the highest median share of on-time moving intervals at 55.19%. Doubling the cache to 32 MiB yielded 54.36% and changed the median moving p95 from 17.39 to 17.19 ms. The editor keeps the 16 MiB default because the larger cache did not improve the share of on-time frames in these trials. The UI draw measurement for the default setting was 1.49 ms. Even with the image still, only 29.05% of callback intervals met the target. Drawing cost alone cannot account for the elapsed time between callbacks.

### Linux preview timing

On the main Ubuntu XWayland 4 GiB run, the median interactive update took 58.4 ms. Of the 20 updates, 3 exceeded 100 ms. The slowest took 178.4 ms. The p95 was 134.3 ms. The 8 GiB run measured 91.6 ms at p95.

The [diagnostic runs](Results/PreviewTiming.json) measure the time from a brightness change to submission of the 1,024-pixel image by the UI, and then to the next animation callback. The callback is the presentation signal in the main test. It cannot tell when a physical screen finished updating. Each of the six runs booted a fresh guest and made 20 changes. The guest order was reversed after the first three. This short profile used a one-second idle interval and skipped startup repetitions. The original measurements stay in the primary tables.

All time columns are p95 in milliseconds. Setter measures the synchronous change to the brightness control. First draw includes the setter, background rendering, pixel transfer and UI submission. Wait measures only the delay from that submission to the callback. Interactive measures the whole interval from input to the callback. Settled measures the later callback for the 2,048-pixel version. Individual p95 values can come from different updates. Over 100 ms counts slow interactive updates. JPEG gives the p95 of the 20 quality-90, 12 MP exports that followed those updates.

| Run | Desktop | Host CPU | Setter | First draw | Wait | Interactive | Settled | Over 100 ms | JPEG |
| ---: | --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| 1 | Ubuntu XWayland · 4 GiB | 34.2% | 1.0 | 56.7 | 20.8 | 71.3 | 212.6 | 0 | 1446.0 |
| 2 | Ubuntu XWayland · 8 GiB | 34.4% | 0.9 | 67.3 | 21.8 | 83.6 | 253.3 | 0 | 1315.1 |
| 3 | Debian VNC · 4 GiB | 35.4% | 1.6 | 105.8 | 85.4 | 194.3 | 412.4 | 8 | 1427.1 |
| 4 | Debian VNC · 4 GiB | 36.3% | 1.5 | 75.5 | 37.2 | 93.2 | 251.4 | 0 | 1276.9 |
| 5 | Ubuntu XWayland · 8 GiB | 74.0% | 2.1 | 264.0 | 19.0 | 272.7 | 698.5 | 5 | 5229.7 |
| 6 | Ubuntu XWayland · 4 GiB | 69.3% | 1.5 | 74.1 | 19.9 | 83.0 | 294.4 | 0 | 3675.0 |

Across these 120 additional updates, 13 took more than 100 ms. The UI had already exceeded 100 ms when it submitted the draw in 7 of them. In the other 6, the elapsed time passed 100 ms between submission and the callback. Both parts of the update contributed to slow frames.

The two additional 4 GiB Ubuntu sessions measured 71.3 and 83.0 ms at p95, compared with 134.3 ms in the main run. All 40 changes in those two runs met the 100 ms goal. On the 4 GiB remote desktop, the two additional sessions measured 194.3 and 93.2 ms for interactive updates and 412.4 and 251.4 ms for settled updates at p95. Of the 40 remote updates, 8 exceeded 100 ms for the first preview and 11 exceeded 300 ms for the larger one. Remote preview times varied even though the main run met both goals. These short tests used different warmup and host loads, so they cannot establish a change in speed or predict network performance.

The two 8 GiB Ubuntu runs differed most. Under an average host CPU load of 34.4%, interactive and settled p95 values were 83.6 and 253.3 ms. At 74.0% CPU they reached 272.7 and 698.5 ms. JPEG export also exceeded three seconds in the final two runs, at 5.23 and 3.67 seconds at p95. Both the editor and other host processes contribute to total CPU. The trials show sensitivity to the test conditions without establishing a single cause.

### Host activity during testing

These readings cover the entire laptop, including the test, the virtual machine where applicable and other running software. They are separate from the application’s idle CPU reading. The [monitor](../tests/Windows/load.py) sampled about once per second from test startup to exit. Launch on Linux is part of the 12 MP run. Launch on Windows used a separate process series. A 48 MP check can be brief, so the last column is only a mean for that run.

| Run | Launch CPU | 12 MP CPU | 12 MP CPU p95 | Minimum free MiB, 12 MP | 48 MP CPU |
| --- | ---: | ---: | ---: | ---: | ---: |
| windows-normal | 36.3% | 59.2% | 99.0% | 7480 | 25.6% |
| windows-software | 66.9% | 20.2% | 36.6% | 8732 | 23.7% |
| debian-x11-4096 | Included | 44.8% | 92.8% | 5643 | 29.8% |
| debian-x11-8192 | Included | 33.7% | 57.5% | 5730 | 52.1% |
| debian-xwayland-4096 | Included | 41.1% | 96.1% | 5183 | 25.7% |
| debian-xwayland-8192 | Included | 30.3% | 59.5% | 5491 | 34.7% |
| ubuntu-x11-4096 | Included | 24.4% | 47.5% | 5536 | 18.5% |
| ubuntu-x11-8192 | Included | 18.6% | 34.1% | 5477 | 25.6% |
| ubuntu-xwayland-4096 | Included | 29.1% | 61.6% | 5560 | 40.2% |
| ubuntu-xwayland-8192 | Included | 28.0% | 54.1% | 5088 | 27.2% |
| debian-remote-4096 | Included | 32.0% | 58.3% | 4533 | 29.6% |

### Startup under load

During qualification, before the direct path setting, two of the 30 original 4 GiB Ubuntu XWayland starts exceeded two seconds. The [rechecks](Results/StartupRechecks.json) each booted a new guest and ran the same self-contained application 30 more times. Startup ends when a fresh process reports a usable window. The separate CPU measurement adds each process’s user and kernel time through exit, so it includes shutdown and work on other threads. Host load is total usage averaged across all processors from guest boot through shutdown. This measurement was unavailable for the original run.

| Session | Median, ms | p95, ms | Over 2 s | Mean host CPU | Process CPU p95, ms |
| --- | ---: | ---: | ---: | ---: | ---: |
| Original | 952.5 | 2210.7 | 2 | — | — |
| Recheck 1 | 2283.1 | 3310.2 | 22 | 88.0% | 3088.5 |
| Recheck 2 | 855.3 | 1043.7 | 0 | 42.7% | 1184.6 |

Across the two additional sessions, 22 of 60 launches took over two seconds. The guest recorded 0 major page faults across those child processes. Load and timing changed across sessions. These observations cannot isolate the effect of host scheduling or predict launch time on a physical SSD.

### Remote desktop comparison

In the same earlier build, the remote 12 MP run reached the interactive preview in 315 ms and the settled preview in 424 ms at p95. The corresponding goals are 100 ms and 300 ms. The [comparison](Results/RemoteComparison.json) tested the original Linux launcher and the 256 KiB setting in both orders. Both builds predate the direct path option. It checked 236 matching application and runtime files, including the original executable under its new name. Each trial booted a fresh 4 GiB Debian guest with software rendering and a read-only VNC client. The client sampled the center of the editor. The final column counts distinct changes it observed during the workload.

Each row covers 30 launches, 20 interactive previews, 20 settled previews, 241 moving frame intervals and 20 JPEG exports. All times are p95. Launch and JPEG targets are 2,000 and 3,000 ms respectively. Memory is the process peak through the JPEG exports. The CPU monitor measured the full host, including the guest, once per second.

| Run | Package | Mean host CPU | Launch, ms | Interactive, ms | Settled, ms | JPEG, ms | Moving ≤ 16.7 ms | Peak, MiB | Viewer changes |
| ---: | --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| 1 | System default | 60.5% | 2305.1 | 114.8 | 327.2 | 2980.0 | 11.62% | 334.1 | 365 |
| 2 | 256 KiB | 83.8% | 4025.9 | 313.3 | 633.8 | 3397.1 | 5.81% | 252.6 | 550 |
| 3 | 256 KiB | 64.6% | 3349.0 | 107.6 | 273.6 | 1287.9 | 18.67% | 254.6 | 377 |
| 4 | System default | 62.1% | 1063.4 | 311.7 | 551.0 | 2156.1 | 18.26% | 332.9 | 436 |

Both orders showed lower peak memory through JPEG export with the launcher setting. Peak memory fell from 333–334 MiB to 253–255 MiB in these trials. The preview timing advantage changed direction between the two orders. Host usage varied, so these tests do not establish a speed improvement.

### Longer sessions and recovery cards

When the editor refreshed the list on Home, discarded recovery cards remained connected to the main window’s theme notifications. A test with 20 empty and 20 populated cards found all 40 still reachable. Each card now tracks its own resources. The [lifetime test](../tests/Editor.Tests/RecoveryListLifetime.cs) found no detached cards after collection, and the visible card still responded to a theme change. Only that focused test requests collection. The editor and the timed runs rely on the runtime’s normal memory management.

Four additional [long-session runs](Results/Endurance.json) used the same 12 MP source, edit sequence and quality-90 encoder. Ubuntu ran in the 8 GiB XWayland guest. The columns labeled First ten and Last ten give the average memory in MiB after a document closed. Peak memory covers the whole process, including the earlier benchmark. Handles are process handles on Windows and file descriptors on Linux. The count of reachable workspaces includes the current iteration until its local variables leave scope. All 500 closes left the decode cache empty.

| Session | First ten | Last ten | Peak, MiB | Handles | Reachable workspaces |
| --- | ---: | ---: | ---: | ---: | ---: |
| Windows, 50 cycles | 268.8 | 269.7 | 365.76 | 639–645 | 1 |
| Windows, 200 cycles | 272.7 | 271.6 | 367.19 | 636–654 | 1 |
| Ubuntu, 50 cycles | 177.7 | 179.5 | 265.41 | 145–147 | 1 |
| Ubuntu, 200 cycles | 179.1 | 176.8 | 262.00 | 145–147 | 1 |

On Windows, the four successive groups of 50 cycles averaged 271.7, 268.9, 270.3 and 270.9 MiB after close. Each sample found one slider and one workspace. The list kept at most 2 observed cards. The process used 25 GDI objects and 28–36 USER objects. Managed memory in use at the most recent collection ranged from 9.8 to 13.3 MiB.

In the 50-cycle Ubuntu test, average memory after close went from 177.7 to 179.5 MiB between the first and last ten closes. In a fresh process, four consecutive groups of 50 averaged 178.6, 176.7, 176.5 and 176.6 MiB. Each sample found one workspace, one slider and 1–2 Home cards. The runtime reported 9.0–10.7 MiB of live managed allocations at the most recent collection.

XWayland was unavailable before the first 200-cycle run. Both the display probe and the runner failed to connect, so the benchmark recorded no samples. The test now waits for GNOME’s window and for the nested desktop to answer before launching. A fresh guest completed the full run. The [endurance record](Results/Endurance.json) keeps both log digests.

### Linux memory change

An earlier 50-cycle Ubuntu run peaked at 387.89 MiB. The 200-cycle test reached 393.55 MiB. A further 500-cycle test revealed a late rise to **434.01 MiB**, above the 400 MiB goal. After 400 cycles the peak had still been only 391.31 MiB. In that earlier run, average free space reported in allocator arenas rose from 201.9 to 256.6 MiB between the first and last 50 cycles. The corresponding space outside the free lists was 25.6 and 25.8 MiB. This suggested that unused memory in the allocator contributed to the increase.

The [Linux launcher](../packaging/start-linux.sh) now sets a 256 KiB threshold before the runtime starts. The [glibc threshold](https://sourceware.org/glibc/manual/latest/html_node/Memory-Allocation-Tunables.html) allows large buffers to use separate mappings that can be returned when they are freed. The script preserves an existing threshold supplied through the environment. The setting applies to the launched process and its children. It makes no change to the system configuration.

These [comparison trials](Results/LinuxMemoryComparison.json) used the earlier build in fresh Ubuntu 8 GiB XWayland guests. Each made 20 quality-90 JPEG exports, one PNG and a crop before the 50 cycles. Both fixed thresholds reduced the peak. The higher one leaves smaller allocations under the ordinary heap policy.

| Setting | Peak, MiB | Last ten closes, mean MiB | JPEG p95, ms |
| --- | ---: | ---: | ---: |
| Original default | 387.89 | 317.27 | 794.1 |
| 128 KiB | 261.05 | 178.41 | 932.0 |
| 256 KiB | 260.70 | 178.33 | 913.3 |

In the first [long comparison](Results/BeforePathEntry/Endurance.json) after changing this default, memory peaked at 266.41 MiB instead of 434.01 MiB over 500 cycles. That is a 38.6% reduction in the measured peak. The following table gives a fresh series on the release candidate.

### Detailed Linux memory check

In a separate Ubuntu XWayland 8 GiB guest, the [instrumented test](../tests/Editor.Tests/AllocationObservation.cs) ran 500 cycles. The 223 files shared by that runner and the release archive matched by SHA-256. The test observed 16–17 allocator heaps, 14–17 process threads and 145–153 file descriptors. Each close left one workspace, one slider, 1–2 Home cards and no cached image data.

Values are MiB. Close RSS averages all 50 observations in each row. Peak RSS is the highest resident memory through the end of that block. The remaining columns average five snapshots, taken every ten cycles. The first close provides an extra baseline in the [raw observations](Results/Endurance.json). The [glibc report](https://man7.org/linux/man-pages/man3/malloc_info.3.html) lists allocated regions and their free space. The difference can include bookkeeping and thread caches. The operating system and runtime count memory differently. The columns overlap and should not be summed.

| Cycles | Close RSS | Peak RSS | Arenas less free space | Free in arenas | Separate maps | Managed committed | Anonymous RSS |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| 1–50 | 182.5 | 264.7 | 15.2 | 9.8 | 16.6 | 17.8 | 57.2 |
| 51–100 | 181.3 | 266.9 | 14.5 | 11.0 | 18.0 | 17.8 | 58.9 |
| 101–150 | 180.9 | 266.9 | 11.9 | 13.7 | 19.4 | 18.0 | 57.3 |
| 151–200 | 180.9 | 266.9 | 11.9 | 13.8 | 18.0 | 18.2 | 56.9 |
| 201–250 | 180.7 | 266.9 | 12.0 | 13.7 | 18.0 | 18.3 | 56.1 |
| 251–300 | 181.1 | 266.9 | 12.3 | 13.8 | 17.3 | 18.3 | 56.9 |
| 301–350 | 182.6 | 266.9 | 12.5 | 14.2 | 18.7 | 18.4 | 58.2 |
| 351–400 | 181.8 | 266.9 | 12.7 | 14.0 | 16.6 | 18.4 | 57.1 |
| 401–450 | 182.1 | 266.9 | 12.7 | 14.0 | 18.0 | 18.6 | 56.4 |
| 451–500 | 183.0 | 266.9 | 12.8 | 14.1 | 17.3 | 18.5 | 57.9 |

The final 500-cycle run peaked at **266.90 MiB**, 167.11 MiB (38.5%) below the earlier peak. Average resident memory after close was 182.5 MiB over the first 50 cycles and 183.0 MiB over the final 50. The final block averaged 14.1 MiB free inside allocator arenas. Across the four shorter sessions and this diagnostic, all 1,000 closes released cached image data.

## What changed during qualification

### Startup

The first Windows package compiled more of the interface code at launch. In separate runs on a busy host, its startup p95 reached 3,845 ms with the normal backend and 3,919 to 5,694 ms with software rendering. The average total host CPU during those runs was 83% to 87%. That includes the editor and other processes.

The release now uses .NET ReadyToRun for the application and its dependencies. To compare the builds, each pair launched both in new processes. The starting order alternated between pairs. The only build change in that comparison was precompilation. This comparison took place before the native JPEG export, recovery list, Windows clipboard and direct path changes. It includes the slow first launch. [Startup comparison samples](Results/StartupComparison.json) identify both payloads.

| Windows path | Earlier median | Precompiled median | Earlier p95 | Precompiled p95 | Faster precompiled launches | Average host CPU |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Normal display | 1,418 ms | 737 ms | 2,101 ms | 1,035 ms | 29 of 30 | 46% |
| Software | 916 ms | 503 ms | 1,067 ms | 635 ms | 30 of 30 | 23% |

The first precompiled launch on the normal display took 4,766 ms. The other 29 were each below 1,036 ms. A p95 below two seconds does not mean that every new installation reaches the target. In that trial the ZIP grew from 45.68 to 52.04 MiB. The Linux archive grew from 43.41 to 49.88 MiB. Both remain under the download limit.

An earlier Ubuntu XWayland 8 GiB run measured a 3,289 ms startup p95, 1,863 ms first preview and 6,367 ms JPEG export. In the precompilation trial the same session measured 1,509 ms, 183 ms and 1,385 ms, respectively. The runs took place under different host loads. The Windows paired comparison provides stronger evidence about the effect of precompilation.

### Preview and frame timing

The renderer partitions large filtered previews into horizontal strips. Each CPU worker has a separate canvas and an integer clip over its own rows. All workers finish before text or other marks are painted. Each window coalesces adjustment events in the same UI turn. It waits for 54 ms of quiet since the last input before requesting the larger preview, including time spent on the smaller image. Obsolete work is canceled. Only the current revision can replace a displayed image.

An isolated development measurement used 20 warmed renders in each direction, with alternating order and the same cached decode. On Windows, the lower median render time for a 1,024-pixel preview fell from 10.35 ms to 5.68 ms. At 2,048 pixels it fell from 37.68 ms to 16.77 ms. This excludes input handling, presentation and compositor scheduling. Pixel comparison covers 69,216,380 pixels per operating system and session.

The initial Windows display experiment compared five configurations. The lowest p95 interval was 17.36 ms with the low-latency DXGI swap chain and a 16 MiB GPU resource cache. The other tested combinations ranged from 17.75 to 30.54 ms. The default Windows path now prioritizes that swap chain. The final runs also measured a static frame loop and actual render-thread markers to separate the time spent on the canvas from the time between frames. The no-motion test is sensitive to the display, OS scheduling and the graphics backend.

### Memory during export

A development run reached 415.8 MiB on Windows and the Linux 8 GiB trials exceeded 400 MiB during repeated open and close cycles. The decode cache was empty at each close. Whole-process peaks include native pages that may remain resident after release. On Linux the editor asks the system allocator to return unused pages at document or large-output boundaries when that function is available.

When a JPEG source is exported at its native crop dimensions, the editor can now decode rows directly into the composition. It keeps one full output bitmap. A 4,000 × 3,000 image uses a 65-row block of 1,040,000 bytes in place of the separate 45.78 MiB decoded source. At 8,000 × 6,000 the block holds 32 rows in 1,024,000 bytes, replacing 183.11 MiB of source pixels. These figures describe the renderer's source buffer only. They exclude decoder internals, encoder, destination, UI, runtime and text.

The [renderer](../src/Editor.Engine/Rendering/Renderer.cs) retains the existing memory admission checks and safety limits. It only divides an image at integer row boundaries when the output is native size. A reduced output continues to use the sampled decoder. The renderer fails a truncated scan before publication. Independent comparisons of the complete pixel arrays include a mirrored, rotated and cropped source, as well as a 12 MP composition with text and drawing.

#### Isolated JPEG memory comparison

A separate [Windows comparison](Results/JpegProfile.json) used four pairs of fresh processes per size, alternating which renderer ran first. Each worker imported a generated project, rendered all pixels at native size and encoded a quality-90 JPEG. The full decode and the row decoder produced identical pixel and file digests in every pair. All 224 shared files in the measurement runner matched the Windows payload. Fixture creation ran in the parent process. These figures measure a single headless worker. The desktop table includes a real window, UI assets and the preceding editing workload.

| Input | Full decode, median peak | Row decode, median peak | Reduction |
| --- | ---: | ---: | ---: |
| 12 MP | 152.555 MiB | 139.010 MiB | 13.545 MiB |
| 48 MP | 436.895 MiB | 386.045 MiB | 50.850 MiB |

The process savings are smaller than the source-buffer sizes. The earlier path could already release a large decoded image before encoding. The OS reports the largest working set across the whole run. The samples also include elapsed times for reproducibility. Host activity varied during the pairs, so the table draws no conclusion about speed.

## Measurement method

- The editor and tests used the Release configuration, .NET runtime 10.0.16, ReadyToRun precompilation and the pinned native libraries, without a debugger. Launch timings used the actual published application. Rendering and memory measurements used the [test runner](../tests/Editor.Tests/Benchmark.cs) with the same editor and engine DLLs. Test instrumentation, creating a deterministic fixture and retaining timing lists add some overhead. The process peak is cumulative.
- Each launch starts a new self-contained process with an empty private profile and waits for the workspace and two render-loop callbacks. Thirty repetitions give the nearest-rank p95, the 29th sorted launch. The OS page cache stays under OS control. No reboot or forced disk cache eviction occurred.
- The source was a synthetic uncropped 4,000 × 3,000 JPEG with detail and noise. Its project included five nonzero adjustments, a Cool filter at 34%, one two-line English and Arabic text object, ten 151-point strokes, a rectangle and an ellipse. A separate 8,000 × 6,000 fixture scaled the same composition. Compression and allocation costs vary with content.
- First preview starts after retaining and verifying the source and ends at the frame callback following the new 1,024-pixel drawing. Twenty opens, each with its own private copy, contribute to the first-preview statistic. Twenty brightness changes contribute to each interaction p95. Both interactive and settled times run from the same input to the callback after the matching 1,024 or 2,048-pixel drawing. This is an application-side presentation proxy. It cannot observe physical scanout.
- Pan and zoom use 241 measured frame intervals after warmup. The image moves and changes scale on each callback. A matching no-motion run uses the same photo and scheduling path. UI drawing time ends when the canvas submits its image draw command. Render-thread time ends at a separate marker executed after the image draw. The interval goal uses consecutive animation callbacks, never the shorter UI drawing duration.
- Each 12 MP JPEG uses quality 90. Twenty timed exports include rendering, encoding, destination validation and publication. Their p95 is the 19th sorted result. A single lossless PNG and a separate native 2,000 × 1,500 JPEG crop are timed independently. The 48 MP test uses a separate process and a single full-resolution quality-90 JPEG. Single observations carry no p95 claim.
- Idle memory is the working set or RSS with no document open. CPU is process CPU seconds divided by elapsed seconds and logical processor count. Peak memory comes from the OS high-water mark. Ten further cycles reopen the original project, edit brightness, apply, flush recovery, export, undo and close. Each asserts that the project stayed byte-identical, the objects and saved state survived, and no decoded pixels remained cached after close. Resident memory can include allocator and runtime pages.
- The [collector](../tests/collect_results.py) checks sample counts, recomputes nearest-rank percentiles and verifies the fraction of the frame intervals within 16.7 ms. The [host monitor](../tests/Windows/load.py) sampled total system CPU once per second in each measured session and in separate comparison trials. This background measurement is separate from the editor's idle CPU fraction. The saved sample lists are in milliseconds except memory and cycle arrays, which are in MiB. Timing counts and threshold comparisons are separate checks.
