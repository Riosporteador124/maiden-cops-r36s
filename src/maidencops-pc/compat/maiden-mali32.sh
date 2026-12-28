#!/bin/bash
# The preparer uses AArch64. Only the ARMv7 game uses these private aliases.
mc_uses_vendor_kms() {
    case ${SDL_VIDEODRIVER:-auto} in auto|[Kk][Mm][Ss][Dd][Rr][Mm]) ;; *) return 1 ;; esac
    [[ -z ${DISPLAY:-} && -z ${WAYLAND_DISPLAY:-} && $(uname -r) == 4.4.* &&
        -c /dev/mali0 && -r /proc/device-tree/compatible ]] &&
        grep -aqF 'rockchip,rk3326' /proc/device-tree/compatible
}

mc_find_mali32() {
    local dir candidate target header
    for dir in /usr/lib/arm-linux-gnueabihf /lib/arm-linux-gnueabihf /usr/lib32 /lib32; do
        for candidate in "$dir/libMali.so" "$dir/libmali-bifrost-g31-rxp0-gbm.so"; do
            [[ -r $candidate ]] || continue
            target=$(readlink -f -- "$candidate") || continue
            case ${target##*/} in libmali-bifrost-g31-*-gbm.so*) ;; *) continue ;; esac
            header=$(od -An -tx1 -N20 "$target" | tr -d '[:space:]') || continue
            [[ $header == 7f454c460101* && ${header:36:4} == 2800 ]] || continue
            printf '%s\n' "$target"
            return 0
        done
    done
    return 1
}

mc_configure_mali32() {
    local driver=$1 dir=$2 name
    for name in libEGL.so libEGL.so.1 libGLESv2.so libGLESv2.so.2 libGLESv3.so; do
        ln -s -- "$driver" "$dir/$name" || return 1
    done
    export ANDROID_SHIM_LIBEGL="$driver" SDL_VIDEO_EGL_DRIVER="$driver" SDL_VIDEO_GL_DRIVER="$driver"
}
