use deep_filter_rt::tract::DfTract;
use ndarray::{ArrayView2, ArrayViewMut2};
use nnnoiseless::DenoiseState;
use std::panic::{catch_unwind, AssertUnwindSafe};

#[no_mangle]
pub extern "C" fn deep_new() -> *mut DfTract {
    catch_unwind(|| Box::into_raw(Box::new(DfTract::default()))).unwrap_or(std::ptr::null_mut())
}

// DeepFilterNet expects normalized mono, unlike RNNoise. Never unwind into .NET.
#[no_mangle]
pub unsafe extern "C" fn deep_frame(
    state: &mut DfTract,
    output: &mut [f32; 480],
    input: &[f32; 480],
    percent: i32,
) -> bool {
    catch_unwind(AssertUnwindSafe(|| {
        // Map 0..100% to the fraction of the enhanced signal in the aligned mix.
        let dry = (100 - percent.clamp(0, 100)) as f32 / 100.;
        state.set_atten_lim(if dry == 0. { 100. } else { -20. * dry.log10() });
        let x = ArrayView2::from_shape((1, 480), input).unwrap();
        let y = ArrayViewMut2::from_shape((1, 480), output).unwrap();
        state.process(x, y).is_ok() && output.iter().all(|v| v.is_finite())
    }))
    .unwrap_or(false)
}

#[no_mangle]
pub unsafe extern "C" fn deep_free(state: *mut DfTract) {
    drop(Box::from_raw(state));
}

type State = DenoiseState<'static>;

#[no_mangle]
pub extern "C" fn noise_new() -> *mut State {
    Box::into_raw(State::new())
}

// The mixer owns the state and passes distinct 10 ms mono buffers at 48 kHz.
#[no_mangle]
pub unsafe extern "C" fn noise_frame(
    state: &mut State,
    output: &mut [f32; 480],
    input: &[f32; 480],
) {
    state.process_frame(output, input);
}

#[no_mangle]
pub unsafe extern "C" fn noise_free(state: *mut State) {
    drop(Box::from_raw(state));
}
