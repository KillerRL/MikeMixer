use nnnoiseless::DenoiseState;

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
