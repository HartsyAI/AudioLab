#!/bin/sh
# A user-owned standalone DAW. Run this file again to open the same installation.
set -eu
umask 077
repository=https://github.com/HartsyAI/AudioLab.git
revision=968cab7512ecd563e0765d9094c13d0cc806c90f
site=http://127.0.0.1:5280
install_dir=${AUDIOLAB_INSTALL_DIR:-"$HOME/.local/share/HartsyAI/AudioLab-DAW"}
src="$install_dir/source"
marker="$install_dir/installed.txt"
checkout="$install_dir/checkout.txt"
fail() { printf '%s\n' "$*" >&2; exit 1; }
desktop_ready() {
    response=$(curl --noproxy '*' -sS --max-time 2 "$site/health" 2>/dev/null) || return 1
    case "$response" in
        *'"status":"ok"'*'"apiVersion":1,'*'"door":"desktop"'*) return 0 ;;
        *) fail "Port 5280 did not answer as AudioLab Desktop." ;;
    esac
}
open_desktop() {
    printf 'AudioLab is ready at %s. For Send to AudioLab, return to SwarmUI and choose Retry.\n' "$site"
    if [ "${AUDIOLAB_NO_OPEN:-}" != 1 ]; then
        if command -v xdg-open >/dev/null; then xdg-open "$site" || true
        elif command -v open >/dev/null; then open "$site" || true
        fi
    fi
    exit 0
}

command -v curl >/dev/null || fail "Install curl and run this installer again."
if desktop_ready; then open_desktop; fi
command -v git >/dev/null || fail "Install Git and run this installer again."
command -v dotnet >/dev/null && dotnet --list-sdks | grep -q '^10\.' ||
    fail "Install the .NET 10 SDK from https://dotnet.microsoft.com/download/dotnet/10.0 first."
case "$install_dir" in /*) ;; *) fail "Use an absolute path for AUDIOLAB_INSTALL_DIR." ;; esac
if [ -e "$install_dir" ] && { [ ! -d "$install_dir" ] || [ -n "$(ls -A "$install_dir")" ]; }; then
    [ -f "$checkout" ] && [ "$(cat "$checkout")" = "$revision" ] ||
        fail "Folder exists or setup was interrupted. Set AUDIOLAB_INSTALL_DIR to an unused folder. Nothing was overwritten."
else
    mkdir -p "$(dirname "$install_dir")"
    if [ ! -d "$install_dir" ]; then mkdir "$install_dir"; fi
    git clone --no-checkout --single-branch --branch main -- "$repository" "$src"
    git -C "$src" checkout --detach "$revision"
    printf '%s\n' "$revision" > "$checkout"
fi
[ -d "$src/.git" ] && [ "$(git -C "$src" remote get-url origin)" = "$repository" ] &&
    [ "$(git -C "$src" rev-parse HEAD)" = "$revision" ] || fail "Unexpected checkout. Choose an unused AUDIOLAB_INSTALL_DIR."
changes=$(git -C "$src" status --porcelain --untracked-files=all)
[ -z "$changes" ] || fail "Local changes detected. The checkout will be left alone."
cd "$src"
server=src/AudioLab.Server
exe=bin/Release/net10.0/AudioLab.Server
if [ ! -f "$marker" ] || [ ! -x "$server/$exe" ]; then
    dotnet build "$server" -c Release
    printf '%s\n' "$revision" > "$marker"
fi
if desktop_ready; then open_desktop; fi
cd "$server"
log="$install_dir/server.log"
nohup "./$exe" --urls "$site" --AudioLab:Door:Kind Desktop --AudioLab:Transcription:SharedDevice true \
    --AudioLab:Transcription:Device cpu >"$log" 2>&1 </dev/null &
pid=$!
tries=0
while [ "$tries" -lt 60 ]; do
    kill -0 "$pid" 2>/dev/null || fail "AudioLab stopped during startup. See $log."
    if desktop_ready; then
        printf 'Started AudioLab (PID %s). To stop it, run kill %s.\n' "$pid" "$pid"
        open_desktop
    fi
    tries=$((tries+1))
    sleep 1
done
fail "AudioLab has not reported ready. See $log."
