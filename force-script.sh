# πMPC Manager 2 - script run on the device (BusyBox ash compatible).
# The PC prepends the variables OP, S (stage folder), D (target folder), F (folder name), BYTES.
# Output protocol, one line each:
#   S <phase> <text>   step          F <name>   file verified or deleted
#   N <count>          files to come B          heartbeat (one per second)
#   E <text>           error         R <ok|rolledback|failed> <text>   final result
#   SIZE <kB>          (backup only, followed by the tar stream)
# Inventory uses NUL separated records instead (see op_inventory).

BASE='/sdcard/VST2 Plugins'
LIMIT=120

say(){ printf '%s\n' "$*"; }
step(){ say "S $1 $2"; }
fail(){ say "E $*"; exit 1; }

valid_stage(){
 case "$1" in /sdcard/.fm2-*) ;; *) return 1 ;; esac
 h=${1#/sdcard/.fm2-}
 case "$h" in ''|*[!0-9a-f]*) return 1 ;; esac
 [ ${#h} -eq 32 ]
}
valid_target(){
 case "$1" in "$BASE"/?*) ;; *) return 1 ;; esac
 n=${1#"$BASE"/}
 case "$n" in */*|.*|-*) return 1 ;; esac
 return 0
}

# Runs a command in the background, prints a heartbeat every second.
# bounded <seconds|0> command...   (0 = no time limit, heartbeats only)
bounded(){
 lim=$1; shift
 "$@" & bp=$!
 t=0
 while kill -0 $bp 2>/dev/null; do
  sleep 1; t=$((t+1)); say B
  if [ "$lim" -gt 0 ] && [ $t -ge "$lim" ]; then kill $bp 2>/dev/null; wait $bp 2>/dev/null; return 124; fi
 done
 wait $bp
}

pid_mpc(){
 pid=$(systemctl show acvs -p MainPID 2>/dev/null) || return 1
 pid=${pid#MainPID=}
 systemctl is-active --quiet acvs 2>/dev/null && [ "$(readlink /proc/$pid/exe 2>/dev/null)" = /usr/bin/MPC ]
}
stopped=0
old=''
stop_mpc(){
 step stop "Stopping MPC…"
 stopped=1
 bounded $LIMIT systemctl stop acvs || { say "E MPC did not stop within $LIMIT s"; return 1; }
 if pidof MPC >/dev/null 2>&1; then say "E MPC still running"; return 1; fi
 step stop "MPC stopped"
}
start_mpc(){
 step start "Starting MPC…"
 bounded 30 systemctl start acvs || { say "E MPC service did not start"; return 1; }
 t=0
 while [ $t -lt 90 ]; do
  if pid_mpc && [ "$pid" != "$old" ]; then
   first=$pid
   sleep 4; say B
   if pid_mpc && [ "$pid" = "$first" ]; then
    step start "New MPC process • PID $pid"
    step start "MPC restarted and stable"
    stopped=0
    return 0
   fi
  fi
  sleep 1; say B; t=$((t+1))
 done
 say "E MPC restart not confirmed"
 return 1
}

setstate(){
 printf '%s\n%s\n%s\n' "$OP" "$D" "$1" > "$S/.state.tmp" && mv "$S/.state.tmp" "$S/.state"
}
getstate(){
 sop=$(sed -n 1p "$1/.state" 2>/dev/null)
 sdest=$(sed -n 2p "$1/.state" 2>/dev/null)
 sstate=$(sed -n 3p "$1/.state" 2>/dev/null)
}
owner_alive(){
 [ -f "$1/.owner" ] && [ ! -L "$1/.owner" ] || return 1
 o=$(cat "$1/.owner" 2>/dev/null)
 case "$o" in ''|*[!0-9]*) return 1 ;; esac
 [ "$o" != "$$" ] && [ -d "/proc/$o" ]
}

# Puts the target back as it was before the operation. Stage $S, op $sop, target $sdest.
undo(){
 if pidof MPC >/dev/null 2>&1; then
  pid_mpc && old=$pid
  stop_mpc || return 1
 fi
 if [ "$sop" != uninstall ] && [ -e "$sdest" ]; then
  step swap "Removing new version…"
  bounded 0 rm -rf "$sdest" || return 1
  [ ! -e "$sdest" ] || return 1
 fi
 if [ -d "$S/old" ]; then
  mv "$S/old" "$sdest" || return 1
  step swap "Previous version restored • $sdest"
 fi
 return 0
}

finish(){
 code=$?
 trap - EXIT
 trap '' HUP INT TERM PIPE
 [ -n "${cp:-}" ] && kill $cp 2>/dev/null
 [ -n "$S" ] && [ -d "$S" ] || exit "$code"
 if [ "$code" = 0 ]; then exit 0; fi
 getstate "$S"
 ok=1; hadold=0; changed=0
 [ -d "$S/old" ] && hadold=1
 if [ "$sstate" = swapped ] || { [ $hadold = 1 ] && [ "$sstate" != committed ]; }; then
  changed=1
  undo || ok=0
 fi
 if [ $ok = 1 ] && [ "$stopped" = 1 ]; then start_mpc || ok=0; fi
 if [ $ok = 1 ]; then
  bounded 0 rm -rf "$S"
  if [ $changed = 1 ] && [ $hadold = 1 ]; then say "R rolledback Previous version restored"; else say "R rolledback Nothing changed on the device"; fi
  exit 1
 fi
 say "R failed Rollback incomplete • temporary folder kept: $S"
 exit 2
}

begin(){
 valid_stage "$S" || fail "Invalid temporary folder"
 trap finish EXIT
 trap 'exit 130' HUP INT TERM PIPE
 echo $$ > "$S/.owner"
 setstate prepared
}

op_install(){
 # Stage already created by the PC, which also wrote this script into it.
 valid_target "$D" || { say "E Invalid target folder"; exit 1; }
 exec 3<&0
 begin
 [ ! -L "$D" ] || fail "Target is a link"
 pid_mpc || fail "MPC service (acvs) not found or not running"
 old=$pid
 step recv "MPC running • PID $old"
 cat <&3 > "$S/payload.tar" & cp=$!
 last=0; idle=0
 while kill -0 $cp 2>/dev/null; do
  sleep 1; say B
  set -- $(ls -ln "$S/payload.tar" 2>/dev/null); sz=${5:-0}
  if [ "$sz" != "$last" ]; then last=$sz; idle=0; else idle=$((idle+1)); fi
  if [ $idle -ge $LIMIT ]; then kill $cp 2>/dev/null; cp=''; fail "No data for $LIMIT s"; fi
 done
 wait $cp; cp=''
 set -- $(ls -ln "$S/payload.tar" 2>/dev/null); sz=${5:-0}
 [ "$sz" = "$BYTES" ] || fail "Upload incomplete ($sz / $BYTES bytes)"
 step verify "Upload complete"
 mkdir "$S/x" || fail "Cannot prepare temporary folder"
 bounded 0 tar xf "$S/payload.tar" -C "$S/x" || fail "Archive extraction failed"
 rm -f "$S/payload.tar"
 while IFS= read -r line; do
  hash=${line%% *}; name=${line#* }
  sum=$(sha256sum "$S/x/payload/$name") || fail "Missing file • $name"
  [ "${sum%% *}" = "$hash" ] || fail "SHA-256 mismatch • $name"
  say "F $name"
 done < "$S/x/index"
 mv "$S/x/payload" "$S/new" || fail "Cannot prepare new folder"
 step verify "All files verified"
 existing=0; [ -e "$D" ] && existing=1
 stop_mpc || exit 1
 if [ $existing = 1 ]; then mv "$D" "$S/old" || fail "Cannot move installed version"; fi
 setstate swapped
 mv "$S/new" "$D" || fail "Replacement failed"
 if [ $existing = 1 ]; then step swap "Updated • $D"; else step swap "Installed • $D"; fi
 start_mpc || exit 1
 setstate committed
 step clean "Removing temporary files…"
 bounded 0 rm -rf "$S"
 trap - EXIT
 if [ $existing = 1 ]; then say "R ok Update verified • MPC restarted"; else say "R ok Installation verified • MPC restarted"; fi
 exit 0
}

op_uninstall(){
 valid_target "$D" || fail "Invalid target folder"
 [ -d "$D" ] && [ ! -L "$D" ] || fail "App not found • $D"
 mkdir "$S" || fail "Cannot create temporary folder"
 begin
 pid_mpc || fail "MPC service (acvs) not found or not running"
 old=$pid
 say "N $(find "$D" -type f | wc -l)"
 stop_mpc || exit 1
 mv "$D" "$S/old" || fail "Cannot move app folder"
 setstate swapped
 step swap "Removed from VST2 Plugins • $D"
 start_mpc || exit 1
 setstate committed
 step clean "Deleting files…"
 find "$S/old" -type f | while IFS= read -r f; do rm -f "$f"; say "F ${f#"$S/old/"}"; done
 bounded 0 rm -rf "$S"
 trap - EXIT
 say "R ok Uninstalled • MPC restarted"
 exit 0
}

# Recover: put back the state from before the interrupted operation.
# Discard: keep the current state and finish the interrupted operation.
op_resolve(){
 valid_stage "$S" || fail "Invalid temporary folder"
 [ -d "$S" ] || fail "Temporary folder not found"
 owner_alive "$S" && fail "An operation is still running on this folder"
 getstate "$S"
 valid_target "$sdest" || fail "Unknown target in temporary folder"
 echo $$ > "$S/.owner"
 pid_mpc && old=$pid
 pidof MPC >/dev/null 2>&1 || stopped=1
 if [ "$OP" = recover ]; then
  undo || { say "R failed Recovery incomplete • $S kept"; exit 2; }
 else
  if [ "$sop" != uninstall ] && [ ! -e "$sdest" ] && [ -d "$S/new" ]; then
   if [ "$stopped" = 0 ]; then stop_mpc || { say "R failed MPC did not stop"; exit 2; }; fi
   mv "$S/new" "$sdest" || { say "R failed Cannot place new version"; exit 2; }
   step swap "New version placed • $sdest"
  fi
 fi
 if [ "$stopped" = 1 ]; then start_mpc || { say "R failed MPC restart not confirmed"; exit 2; }; fi
 step clean "Removing temporary files…"
 bounded 0 rm -rf "$S"
 if [ "$OP" = recover ]; then say "R ok Previous state restored"; else say "R ok Operation completed • temporary files removed"; fi
 exit 0
}

op_backup(){
 cd "$BASE" 2>/dev/null || fail "VST2 Plugins folder not found"
 case "$F" in ''|*/*|.*|-*) fail "Invalid folder name" ;; esac
 [ -d "$F" ] && [ ! -L "$F" ] || fail "App not found • $F"
 set -- $(du -sk "$F")
 say "SIZE $1"
 exec tar cf - "$F"
}

op_inventory(){
 printf 'H\000%s\000%s\000%s\000' "$(hostname)" "$(uname -m)" "$( [ -x /usr/bin/MPC ] && echo 1 || echo 0 )"
 for s in /sdcard/.fm2-*; do
  [ -d "$s" ] && [ ! -L "$s" ] || continue
  valid_stage "$s" || continue
  owner_alive "$s" && continue
  getstate "$s"
  if [ "$sstate" = swapped ] || { [ -d "$s/old" ] && [ "$sstate" != committed ]; }; then
   printf 'L\000%s\000%s\000%s\000' "$s" "$sop" "$sdest"
  elif rm -rf "$s" && [ ! -e "$s" ]; then
   printf 'C\000%s\000' "$s"
  else
   printf 'X\000%s\000' "$s"
  fi
 done
 for s in /sdcard/.fm-*; do
  [ -d "$s" ] && printf 'V\000%s\000' "$s"
 done
 for d in "$BASE"/* /media/ForceHD/'VST2 Plugins'/* /media/SdCard32/'VST2 Plugins'/* /sdcard/Synths/* /data/mpc-addins/*; do
  [ -d "$d" ] || continue
  for m in mpc-plugin.json plugin.json addin.manifest; do
   [ -f "$d/$m" ] || continue
   sz=$(du -sk "$d" 2>/dev/null); sz=${sz%%[!0-9]*}
   dt=$(stat -c %Y "$d" 2>/dev/null || date -r "$d" +%s 2>/dev/null)
   printf 'A\000%s\000' "$d"; cat "$d/$m"; printf '\000%s\000%s\000' "$sz" "$dt"; break
  done
 done
}

case "$OP" in
 install) op_install ;;
 uninstall) op_uninstall ;;
 recover|discard) op_resolve ;;
 backup) op_backup ;;
 inventory) op_inventory ;;
 *) fail "Unknown operation" ;;
esac
