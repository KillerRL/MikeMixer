use std::os::windows::process::CommandExt;
use std::{
    io::{self, Write},
    path::PathBuf,
    sync::{Arc, Mutex},
};
use usbip_audio::{
    uac2::{Uac2Config, Uac2Device, Uac2Streams},
    usbip_exe, Clock, MonotonicClock, Server,
};

// Each stereo frame is stamped with its absolute position on the shared USB clock.
// A missing frame is silence, never a sample left over from a previous revolution.
const FRAMES: usize = 8192;
struct Cable(Mutex<Vec<(u64, [i32; 2])>>);
impl Cable {
    fn new() -> Self {
        Self(Mutex::new(vec![(u64::MAX, [0; 2]); FRAMES]))
    }
}
#[link(name = "avrt")]
extern "system" {
    fn AvSetMmThreadCharacteristicsW(task: *const u16, index: *mut u32) -> isize;
}
// The library owns the transfer threads; the clock is the one hook every pacing thread calls.
struct AudioClock(MonotonicClock);
impl Clock for AudioClock {
    fn now_ns(&self) -> u64 {
        boost();
        self.0.now_ns()
    }
}
fn boost() {
    thread_local!(static BOOSTED: std::cell::Cell<bool> = const { std::cell::Cell::new(false) });
    if !BOOSTED.replace(true) {
        let task: Vec<u16> = "Pro Audio\0".encode_utf16().collect();
        let mut index = 0;
        // Windows releases the registration when the thread ends.
        unsafe { AvSetMmThreadCharacteristicsW(task.as_ptr(), &mut index) };
    }
}
impl Uac2Streams for Cable {
    fn playback(&self, frame: u64, input: &[i32]) {
        let mut ring = self.0.lock().unwrap();
        for (i, pair) in input.chunks_exact(2).enumerate() {
            let n = frame + i as u64;
            ring[n as usize % FRAMES] = (n, [pair[0], pair[1]]);
        }
    }
    fn capture(&self, frame: u64, output: &mut [i32]) {
        let ring = self.0.lock().unwrap();
        for (i, pair) in output.chunks_exact_mut(2).enumerate() {
            let n = frame + i as u64;
            let (stamp, value) = ring[n as usize % FRAMES];
            pair.copy_from_slice(if stamp == n { &value } else { &[0, 0] });
        }
    }
}
// Keep the USBip client invisible when launched from a GUI process.
fn client(exe: &std::path::Path, args: &[&str]) -> Result<String, String> {
    let out = std::process::Command::new(exe)
        .creation_flags(0x08000000)
        .args(args)
        .output()
        .map_err(|e| e.to_string())?;
    let stdout = String::from_utf8_lossy(&out.stdout).trim().to_owned();
    if !out.status.success() {
        return Err(format!("{stdout} {}", String::from_utf8_lossy(&out.stderr)));
    }
    Ok(stdout)
}
struct Ports(PathBuf, Vec<u32>);
impl Drop for Ports {
    fn drop(&mut self) {
        for port in self.1.drain(..).rev() {
            if let Err(e) = client(&self.0, &["detach", "--port", &port.to_string()]) {
                eprintln!("{e}");
            }
        }
    }
}
fn main() -> Result<(), String> {
    let server = Server::start(0, Arc::new(AudioClock(MonotonicClock::new()))).map_err(|e| e.to_string())?;
    let mut ports = Ports(usbip_exe::find().ok_or("USBIP-Win2 ausente")?, vec![]);
    for (index, key) in ["Main", "Aux", "B1", "B2"].iter().enumerate() {
        let cfg = Uac2Config {
            vendor_id: 0x1209,
            product_id: 0x0001, // pid.codes test device, local prototype only
            bcd_device: 0x0100,
            manufacturer: "MikeMixer".into(),
            product: format!("MikeMixer {key} USB"),
            serial: format!("MikeMixer-{key}-01"),
            sample_rate: 48000,
            playback_channels: 2,
            capture_channels: 2,
            playback_name: Some(format!("MikeMixer {key} Playback")),
            capture_name: Some(format!("MikeMixer {key} Capture")),
            capture_connector: false,
        };
        let bus = format!("1-{}", index + 1);
        server.add(&bus, Arc::new(Uac2Device::new(cfg, Cable::new())?));
        let port = client(
            &ports.0,
            &[
                "--tcp-port",
                &server.port().to_string(),
                "attach",
                "--remote",
                "127.0.0.1",
                "--bus-id",
                &bus,
                "--once",
                "--terse",
            ],
        )?
        .parse::<u32>()
        .map_err(|e| e.to_string())?;
        ports.1.push(port);
        println!("{key} {port}");
    }
    println!("ready");
    io::stdout().flush().map_err(|e| e.to_string())?;
    io::stdin()
        .read_line(&mut String::new())
        .map_err(|e| e.to_string())?;
    Ok(())
}

#[test]
fn stereo_wrap_gap_and_isolation() {
    let c = Cable::new();
    let d = Cable::new();
    let mut out = [-1; 8];
    c.playback(8191, &[1, 2, 3, 4]);
    c.capture(8190, &mut out);
    assert_eq!(out, [0, 0, 1, 2, 3, 4, 0, 0]);
    d.capture(8190, &mut out);
    assert_eq!(out, [0; 8]);
    c.capture(8190 + FRAMES as u64, &mut out);
    assert_eq!(out, [0; 8]);
}
