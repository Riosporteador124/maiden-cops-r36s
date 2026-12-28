#!/bin/bash
set -euo pipefail
port=$(CDPATH= cd -- "$(dirname -- "$0")" && pwd -P)
cd -- "$port"
mkdir -p reports saves/state saves/config
exec 9>"/tmp/portlandia-session-${port##*/}.lock"
if command -v flock >/dev/null 2>&1; then flock -n 9 2>/dev/null || exit 0; fi
exec > reports/ports.log 2>&1
[[ $(uname -m) == aarch64 ]] || { echo 'Este adaptador requiere Linux AArch64.'; exit 4; }
source "$port/compat/portcompat.sh"
source "$port/compat/pc-progress.sh" || exit 4
portcompat_detect
portcompat_load_control N
portcompat_controls /opt/inttools/gamecontrollerdb.txt
portcompat_apply_backends
[[ ! -r $port/memory-reserve.sh ]] || source "$port/memory-reserve.sh"
firmware_graphics_dir=
mc_graphics_dir=
source "$port/compat/armhf-graphics.sh" || exit 4
restore=0
child=
clocks_guard=
clocks_started=0
run_clocks() {
    local py=
    if command -v python3 >/dev/null 2>&1; then py=$(command -v python3); fi
    [[ -n $py && -r $port/port_clocks.py ]] || return 0
    portcompat_priv "$py" -B "$port/port_clocks.py" "$@" || true
}
cleanup() {
    if [[ -n $clocks_guard ]]; then kill "$clocks_guard" 2>/dev/null || true; wait "$clocks_guard" 2>/dev/null || true; clocks_guard=; fi
    if [[ -n $child ]]; then kill -TERM "$child" 2>/dev/null || true; wait "$child" || true; fi
    if [[ $clocks_started == 1 ]]; then run_clocks restore; clocks_started=0; fi
    if declare -F fanatico_memory_stop >/dev/null 2>&1; then fanatico_memory_stop || true; fi
    pc32_release_graphics
    if [[ -n $mc_graphics_dir ]]; then
        for name in libEGL.so libEGL.so.1 libGLESv2.so libGLESv2.so.2 libGLESv3.so; do
            rm -f -- "$mc_graphics_dir/$name"
        done
        rmdir -- "$mc_graphics_dir" || true
    fi
    if [[ $firmware_graphics_dir == /tmp/portlandia-graphics.* ]]; then
        rm -f -- "$firmware_graphics_dir/libEGL.so.1" "$firmware_graphics_dir/libGLESv2.so.2" \
            "$firmware_graphics_dir/libgbm.so.1" "$firmware_graphics_dir/libMali.so"
        rmdir -- "$firmware_graphics_dir" || true
    fi
    portcompat_finish
    [[ $restore != 1 ]] || portcompat_priv systemctl start emulationstation.service || true
}
trap cleanup EXIT
trap 'exit 143' INT TERM HUP
if [[ ${PORTLANDIA_STOP_ES:-auto} != 0 ]] && portcompat_is_r36_validated &&
   command -v systemctl >/dev/null 2>&1 && systemctl is-active --quiet emulationstation.service 2>/dev/null; then
    portcompat_priv systemctl stop emulationstation.service && restore=1 || true
fi
mc_egl_driver=${SDL_VIDEO_EGL_DRIVER:-}
mc_gl_driver=${SDL_VIDEO_GL_DRIVER:-}
unset LD_PRELOAD LD_LIBRARY_PATH PYTHONHOME PYTHONPATH
if [[ -r $port/compat/native-graphics.sh ]]; then source "$port/compat/native-graphics.sh"; fi
if [[ -r $port/preflight.sh ]]; then source "$port/preflight.sh"; fi
export PYTHONDONTWRITEBYTECODE=1 PYTHONUNBUFFERED=1
[[ ! -r /etc/ssl/certs/ca-certificates.crt ]] || export SSL_CERT_FILE=/etc/ssl/certs/ca-certificates.crt
python="$port/console-preparer/python/bin/python3.12"
loader="$port/runtime/ld-linux-aarch64.so.1"
[[ -x $loader ]] || chmod u+x "$loader" || exit 4
run_python() {
    PYTHONHOME="$port/console-preparer/python" PYTHONPATH="$port:$port/console-preparer/python/lib/python3.12/site-packages" \
        "$loader" --library-path "$port/console-preparer/python/lib:$port/runtime/lib" "$python" -B -s "$port/preparar.py" --root "$port" "$@"
}
mc_is_ready() {
    if [[ ${DANI_FORCE_PREP_CHECK:-0} != 1 && -s $port/game/installed.json && -s $port/tools/inputs.json && -s $port/game/maidencops.apk && -s $port/game/fmod/fmod.pak && ! -e $port/.source-cleanup.pending.json && ! -d $port/.preparacion ]]; then
        local want_rec
        want_rec=$(grep -m1 '"recipe"' "$port/tools/inputs.json" 2>/dev/null | sed 's/.*"recipe"[[:space:]]*:[[:space:]]*"\([^"]*\)".*/\1/' || true)
        if [[ -n $want_rec ]] && grep -Fq "\"$want_rec\"" "$port/game/installed.json" 2>/dev/null; then
            return 0
        fi
    fi
    if command -v python3 >/dev/null 2>&1; then
        PYTHONPATH="$port" PYTHONDONTWRITEBYTECODE=1 python3 -B -s "$port/preparar.py" --root "$port" --check >/dev/null 2>&1 && return 0
    fi
    run_python --check
}
if ! mc_is_ready; then
    status="$port/reports/install.status"
    export DANI_PREP_STATUS="$status"
    printf '1\nCOMPROBANDO ARCHIVOS ORIGINALES\nSELECT Y START PARA CANCELAR\n0\n' > "$status"
    sha256sum -c preparador.sha256 >/dev/null || exit 4
    PYTHONHOME="$port/console-preparer/python" PYTHONPATH="$port:$port/console-preparer/python/lib/python3.12/site-packages" \
        "$loader" --library-path "$port/console-preparer/python/lib:$port/runtime/lib" "$python" -B -s "$port/preparar.py" --root "$port" \
        > "$port/reports/instalacion.log" 2>&1 &
    child=$!
    if ! port_progress "$port/console-preparer/progress" "$port/runtime" "$status" "$child" 'Maiden Cops'; then
        kill -TERM "$child" 2>/dev/null || true
        wait "$child" || true
        child=
        exit 2
    fi
    wait "$child" || { child=; exit 2; }
    child=
    run_python --check || exit 4
fi
unset PYTHONHOME PYTHONPATH DANI_PREP_STATUS
ulimit -c 0
arm_libs=$(portcompat_arm32_libdirs)
export UA_DISPLAY=sdl UA_SDK_INT=22 UA_FPS="${UA_FPS:-0}" UA_FRAME_RATE=desktop
export UA_SWAP_INTERVAL="${UA_SWAP_INTERVAL:-1}" UA_ASPECT="${UA_ASPECT:-fill}" UA_GL_MEMO=0 UA_GL_DSCLEAR=0 UA_THREAD_PRIORITY=1
export UA_PAD_NAME='Microsoft X-Box 360 pad' UA_DPAD_STICK="${UA_DPAD_STICK:-1}" UA_KEEP_LOGS="${UA_KEEP_LOGS:-0}"
export UA_FMOD_DATA="$port/game/fmod"
export SDL_GAMECONTROLLER_USE_BUTTON_LABELS=0
export XDG_CONFIG_HOME="$port/saves/config"
export UA_STATE_DIR="$port/saves/state"
export MALLOC_ARENA_MAX=2
unset UA_KEYMAP UA_RENDER_SCALE UA_RENDER_SIZE UA_INPUT_SCRIPT UA_SIM_PANEL
if [[ $(uname -r) == 4.4.* && -z ${ANDROID_SLES_OUTPUT:-} ]] && command -v aplay >/dev/null; then
    export ANDROID_SLES_OUTPUT=pipe
    export ANDROID_SLES_PIPE_CMD='aplay -q -t raw -f S16_LE -r 48000 -c 2 --buffer-time=85333 --period-time=21333 - || exec aplay -q -D plughw:0,0 -t raw -f S16_LE -r 48000 -c 2 --buffer-time=85333 --period-time=21333 -'
fi
if declare -F fanatico_memory_start >/dev/null 2>&1; then fanatico_memory_start || true; fi
if [[ -r $port/port_clocks.py ]]; then
    run_clocks start
    clocks_started=1
fi
source "$port/compat/portlibs.sh" || exit 4
game_libs="$port/game/lib${arm_libs:+:$arm_libs}"
if [[ -n $firmware_graphics_dir ]]; then
    if [[ -n $mc_egl_driver ]]; then export SDL_VIDEO_EGL_DRIVER="$mc_egl_driver"; else unset SDL_VIDEO_EGL_DRIVER; fi
    if [[ -n $mc_gl_driver ]]; then export SDL_VIDEO_GL_DRIVER="$mc_gl_driver"; else unset SDL_VIDEO_GL_DRIVER; fi
fi
source "$port/compat/maiden-mali32.sh"
if pc32_prepare "$game_libs"; then
    game_libs=$pc32_game_path
else
    if mc_uses_vendor_kms && mali32=$(mc_find_mali32); then
        mc_graphics_dir=$(mktemp -d /tmp/maidencops-egl32.XXXXXXXX)
        mc_configure_mali32 "$mali32" "$mc_graphics_dir"
        game_libs="$mc_graphics_dir:$game_libs"
    fi
    portlibs_select "$port" "$port/maidencops-host" "$game_libs" || exit 4
    if [[ -n $mc_graphics_dir ]]; then
        [[ -x $port/compat/maiden-egl-check ]] || chmod u+x "$port/compat/maiden-egl-check"
        PORTLIBS_PREFIX=("${PORTLIBS_RUN[@]:0:${#PORTLIBS_RUN[@]}-1}")
        LD_LIBRARY_PATH="$game_libs" "${PORTLIBS_PREFIX[@]}" "$port/compat/maiden-egl-check" "$mali32" || exit 4
    fi
fi
portcompat_before_exec "$port/maidencops-host" || true
cd -- "$port/game"
HOME="$port/saves" LD_LIBRARY_PATH="$game_libs" "${PORTLIBS_RUN[@]}" "$port/game" 9>&- &
child=$!
if [[ $clocks_started == 1 ]] && command -v python3 >/dev/null 2>&1; then
    portcompat_priv "$(command -v python3)" -B "$port/port_clocks.py" guard "$child" >/dev/null 2>&1 &
    clocks_guard=$!
fi
result=0
wait "$child" || result=$?
child=
printf 'MAIDENCOPS_EXIT=%s\n' "$result"
exit "$result"
