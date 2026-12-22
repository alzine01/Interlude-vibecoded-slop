use minacalc_rs::{Calc, CalcMode, Note};
use serde::{Deserialize, Serialize};
use std::io::{self, BufRead};

#[derive(Deserialize)]
struct Request {
    keys: u32,
    rate: f64,
    score_goal: f64,
    /// The rate the ssr is rated at, when that differs from the chart's own rate
    #[serde(default)]
    ssr_rate: Option<f64>,
    notes: Vec<InputNote>,
}
#[derive(Deserialize)]
struct InputNote {
    notes: u32,
    row_time: f64,
}
#[derive(Serialize)]
struct Response {
    overall: f32,
    ssr_overall: f32,
    /// Per-skillset SSRs of a score, which is what Etterna aggregates into player ratings
    ssr_stream: f32,
    ssr_jumpstream: f32,
    ssr_handstream: f32,
    ssr_stamina: f32,
    ssr_jackspeed: f32,
    ssr_chordjack: f32,
    ssr_technical: f32,
    stream: f32,
    jumpstream: f32,
    handstream: f32,
    stamina: f32,
    jackspeed: f32,
    chordjack: f32,
    technical: f32,
    error: Option<String>,
}

impl Response {
    fn failed(error: String) -> Self {
        Response {
            overall: 0.0,
            ssr_overall: 0.0,
            ssr_stream: 0.0,
            ssr_jumpstream: 0.0,
            ssr_handstream: 0.0,
            ssr_stamina: 0.0,
            ssr_jackspeed: 0.0,
            ssr_chordjack: 0.0,
            ssr_technical: 0.0,
            stream: 0.0,
            jumpstream: 0.0,
            handstream: 0.0,
            stamina: 0.0,
            jackspeed: 0.0,
            chordjack: 0.0,
            technical: 0.0,
            error: Some(error),
        }
    }
}

fn calculate(calc: &Calc, request: Request) -> Result<Response, String> {
    if !matches!(request.keys, 4 | 6 | 7) {
        return Err(format!("MinaCalc supports 4K, 6K, and 7K (got {}K)", request.keys));
    }
    if !request.rate.is_finite() || request.rate <= 0.0 {
        return Err("rate must be a finite positive number".into());
    }
    if !request.score_goal.is_finite() || !(0.0..=1.0).contains(&request.score_goal) {
        return Err("score_goal must be between 0 and 1".into());
    }
    let notes: Vec<Note> = request.notes.into_iter()
        .map(|n| Note { notes: n.notes, row_time: n.row_time as f32 })
        .collect();
    let result = calc.calc_at_rate(&notes, request.rate as f32, 0.93, request.keys, CalcMode::Msd)
        .map_err(|e| e.to_string())?;
    let ssr_rate = request.ssr_rate.unwrap_or(request.rate);
    if !ssr_rate.is_finite() || ssr_rate <= 0.0 {
        return Err("ssr_rate must be a finite positive number".into());
    }
    let ssr = calc.calc_at_rate(&notes, ssr_rate as f32, request.score_goal as f32, request.keys, CalcMode::Ssr)
        .map_err(|e| e.to_string())?;
    Ok(Response {
        overall: result.overall,
        ssr_overall: ssr.overall,
        ssr_stream: ssr.stream,
        ssr_jumpstream: ssr.jumpstream,
        ssr_handstream: ssr.handstream,
        ssr_stamina: ssr.stamina,
        ssr_jackspeed: ssr.jackspeed,
        ssr_chordjack: ssr.chordjack,
        ssr_technical: ssr.technical,
        stream: result.stream,
        jumpstream: result.jumpstream,
        handstream: result.handstream,
        stamina: result.stamina,
        jackspeed: result.jackspeed,
        chordjack: result.chordjack,
        technical: result.technical,
        error: None,
    })
}

fn main() {
    let stdin = io::stdin();
    let mut calc = match Calc::new() {
        Ok(c) => c,
        Err(e) => { eprintln!("MinaCalc init failed: {e}"); std::process::exit(2); }
    };
    for line in stdin.lock().lines() {
        let response = match line {
            Ok(line) => match serde_json::from_str::<Request>(&line) {
                Ok(request) => {
                    calculate(&calc, request).unwrap_or_else(Response::failed)
                }
                Err(e) => Response::failed(format!("invalid request: {e}")),
            },
            Err(e) => Response::failed(format!("stdin error: {e}")),
        };
        println!("{}", serde_json::to_string(&response).unwrap());
    }
}
