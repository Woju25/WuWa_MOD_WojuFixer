use std::{
    collections::HashMap,
    path::PathBuf,
    sync::{Arc, atomic::AtomicBool},
};

use wuwa_mod_core::{
    config::{self, CharacterConfig},
    events::{EventSink, PipelineEvent},
    FixApplicationService, FixRequest,
};

struct StderrLogger;
impl log::Log for StderrLogger {
    fn enabled(&self, metadata: &log::Metadata) -> bool { metadata.level() <= log::Level::Info }
    fn log(&self, record: &log::Record) {
        if self.enabled(record.metadata()) {
            eprintln!("[{}] {}", record.level(), record.args());
        }
    }
    fn flush(&self) {}
}
static LOGGER: StderrLogger = StderrLogger;

struct JsonEventSink;
impl EventSink for JsonEventSink {
    fn emit(&self, event: PipelineEvent) {
        println!("{}", serde_json::json!({"type":"event","data":event}));
    }
}

fn parse_args() -> Result<(PathBuf, bool, u8), String> {
    let mut args = std::env::args().skip(1);
    let mut path = None;
    let mut dry_run = false;\n    // Moonholder AeroFixer modes: 1 = TexCoord override, 2 = texture mirror flip.\n    let mut aero_fix_mode: u8 = 1;
    while let Some(arg) = args.next() {
        match arg.as_str() {
            "--path" | "-p" => path = args.next().map(PathBuf::from),
            "--dry-run" => dry_run = true,\n            "--aero-fix" => {\n                let value = args.next().ok_or("--aero-fix requires 0, 1, or 2")?;\n                aero_fix_mode = value.parse::<u8>().map_err(|_| "--aero-fix requires 0, 1, or 2")?;\n                if aero_fix_mode > 2 { return Err("--aero-fix requires 0, 1, or 2".into()); }\n            },
            "--help" | "-h" => return Err("Usage: WojuRoverFix.exe --path <MOD_FOLDER> [--dry-run] [--aero-fix 0|1|2]".into()),
            _ => return Err(format!("Unknown argument: {arg}")),
        }
    }
    let path = path.ok_or("Missing required --path <MOD_FOLDER>")?;
    if !path.is_dir() { return Err(format!("Mod folder does not exist: {}", path.display())); }
    Ok((path, dry_run, aero_fix_mode))
}

#[tokio::main]
async fn main() {
    let _ = log::set_logger(&LOGGER).map(|()| log::set_max_level(log::LevelFilter::Info));
    let (path, dry_run, aero_fix_mode) = match parse_args() {
        Ok(v) => v,
        Err(e) => {
            eprintln!("{}", serde_json::json!({"type":"error","message":e}));
            std::process::exit(2);
        }
    };

    config::init_config().await;
    let all = config::config();
    let rover_configs: HashMap<String, CharacterConfig> = all.characters_ref()
        .iter()
        .filter(|(name, _)| name.to_ascii_lowercase().contains("rover"))
        .map(|(name, cfg)| (name.clone(), cfg.clone()))
        .collect();

    if rover_configs.is_empty() {
        eprintln!("{}", serde_json::json!({"type":"error","message":"Moonholder v4.0.3 config contains no Rover profiles."}));
        std::process::exit(3);
    }

    let mut options = wuwa_mod_core::FixerOptions::default();
    options.enable_dhash_convert = true;
    // Enable Moonholder's complete texture/hash adaptation pipeline for Rover profiles.\n    options.enable_texture_override = true;
    options.enable_stable_texture = false;
    options.enable_fix_aemeath_mech = false;
    options.enable_rendering33_fix = false;
    options.aero_fix_mode = aero_fix_mode;
    options.dry_run = dry_run;

    println!("{}", serde_json::json!({"type":"engine","upstream":"Moonholder Wuwa_Mod_Fixer","revision":"c69f7157ba56abaf678df49db0d5adf550def34c","rover_profiles":rover_configs.keys().collect::<Vec<_>>(),"aero_fix_mode":aero_fix_mode}));\n    let request = FixRequest::new(&path, options);
    let service = FixApplicationService::new(rover_configs);
    let report = service.execute(&request, Arc::new(JsonEventSink), Arc::new(AtomicBool::new(false)));

    println!("{}", serde_json::json!({"type":"report","data":report}));
    if report.summary.failure_count > 0 {
        std::process::exit(1);
    }
}
