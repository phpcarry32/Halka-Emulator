#!/usr/bin/env bash
# Tries Halka against real Android. Needs KVM. By running this you accept Google's Android SDK license.
# Usage: live.sh <folder with halka> <output folder> [android version] [type]
set -u
bin=$1; out=$2; version=${3:-17}; type=${4:-play}
mkdir -p "$out"
bad=0
# "halka" must be a real program on the PATH, because timeout cannot run shell functions.
PATH="$(cd "$bin" && pwd):$PATH"; export PATH
# Git Bash would otherwise turn /sdcard into a Windows path.
export MSYS_NO_PATHCONV=1 MSYS2_ARG_CONV_EXCL='*'
# Windows keeps a "python3" that only opens the Store, so take the first one that really runs.
python=$(type -ap python3 python | while read -r p; do "$p" -c "" > /dev/null 2>&1 < /dev/null && { echo "$p"; break; }; done)
[ -n "$python" ] || { echo "Python is missing"; exit 1; }
# check <name> <pattern the output must contain> <command...>
check() {
  local name=$1 want=$2; shift 2
  local t=$SECONDS text code
  timeout "${LIMIT:-60}" "$@" > "$out/last.txt" 2>&1 < /dev/null; code=$?
  text=$(tr '\r' '\n' < "$out/last.txt")
  [ -r /proc/meminfo ] && name="$name [$(awk '/MemAvailable/{printf "%d", $2/1024}' /proc/meminfo) MB free]"
  if [ $code -eq 0 ] && grep -qE -- "$want" <<<"$text"; then echo "PASS $name ($((SECONDS - t)) s) $(tail -n1 <<<"$text" | cut -c1-120)"
  else bad=$((bad + 1)); echo "FAIL $name (code $code, $((SECONDS - t)) s)"; tail -n 12 <<<"$text" | cut -c1-300 | sed 's/^/     /'; fi
}
# A slow machine needs a moment until what was set shows, or until the storage is open again after a start.
soon() { local want=$1; shift; for _ in $(seq 10); do timeout 20 "$@" 2>&1 < /dev/null | grep -qE -- "$want" && return; sleep 3; done; }
yes yes | halka setup --android "$version" --type "$type" | tr '\r' '\n' | tail -n 1
halka config gpu swiftshader_indirect; halka config cores 3
check doctor "Hardware acceleration" halka doctor
LIMIT=640 check "first start" Ready halka start
if [ $bad -gt 1 ]; then halka logs | tail -n 40; echo "Android did not start; the rest is skipped."; exit 1; fi
check "home screen is there" "mCurrentFocus=Window.*[Ll]auncher" halka shell "dumpsys window | grep mCurrentFocus"
check status Running halka status
check "screen stays on" "2147483647" halka shell "settings get system screen_off_timeout"
sleep 15
LIMIT=90 check screenshot "\.png" halka screenshot "$out/home.png"
halka picture-test
LIMIT=320 check "live screen" "Passed!" env HALKA_LIVE="$out" dotnet test tests/Halka.Tests --filter LiveTests
check "send sms" "" halka sms 01700000000 "Hello from Halka"
for i in $(seq 15); do halka shell "content query --uri content://sms/inbox --projection address:body" | grep -q "Hello from Halka" && break; sleep 4; [ "$i" = 8 ] && halka sms 01700000000 "Hello from Halka"; done
check "sms arrived" "Hello from Halka" halka shell "content query --uri content://sms/inbox --projection address:body"
[ "$(tail -n1 "$out/last.txt" | grep -c Hello)" = 1 ] || { halka shell "content query --uri content://sms --projection address:body:type; getprop gsm.sim.state; getprop gsm.operator.alpha; cmd role get-role-holders android.app.role.SMS; logcat -d -b radio -t 4000 | grep -iE 'sms|deliver' | tail -n 25; logcat -d | grep -iE 'InboundSms|SmsReceiver|sms_?deliver' | tail -n 15" | cut -c1-240 | sed 's/^/     /'; }
check call "" halka call 01711111111
sleep 3
check "phone rings" "mCallState=1" halka shell "dumpsys telephony.registry | grep mCallState"
check hangup "" halka hangup 01711111111
for n in 5g 4g 3g full; do check "network $n" "" halka network $n; done
check signal "" halka signal 2
check "gps" "" halka gps 23.8103 90.4125
check "battery" "" halka battery 23 unplugged
sleep 2
sleep 3
check "battery is 23" "level: 23" halka shell "dumpsys battery"
check "internet" "VALIDATED" halka shell "dumpsys connectivity | grep -m1 -o VALIDATED"
check "wifi off" "" halka wifi off
sleep 3
check "wifi is off" "disabled" halka shell "cmd wifi status"
check "wifi on" "" halka wifi on
check "airplane on" "" halka airplane on
check "airplane off" "" halka airplane off
check "bluetooth off" "" halka bluetooth off
check "data off" "" halka data off
check "data on" "" halka data on
check dark "" halka dark on
check "dark is on" "yes" halka shell "cmd uimode night"
check brightness "" halka brightness 60
check font "" halka font 1.1
check volume "" halka volume 40
check "volume button" "" halka key volume-up
LIMIT=120 check "dns adguard" "In use now|in use now" halka dns adguard
check "ads are not found" "\((0\.0\.0\.0|127\.0\.0\.1)\)|unknown host" halka shell "ping -c 1 -W 1 doubleclick.net 2>&1; true"
LIMIT=120 check "dns that does not exist" "" "$BASH" -c "halka dns no-such-server.example.com 2>&1 | grep 'did not answer'"
check "the earlier dns stays" "dns.adguard-dns.com" halka shell "settings get global private_dns_specifier"
check "dns is shown" "dns.adguard-dns.com" halka dns
check "dns off" "Automatic" halka dns off
check "without it they are" "PING [^ ]* \((1[013-9]|[2-9])" halka shell "ping -c 1 -W 1 googleadservices.com 2>&1; true"
check timezone "" halka timezone Asia/Dhaka
soon Asia/Dhaka halka shell "getprop persist.sys.timezone"
check "timezone is set" "Asia/Dhaka" halka shell "getprop persist.sys.timezone"
"$python" "$(dirname "$0")/proxy.py" "$out/net.log" & net=$!
# On a busy machine Python can take long to begin; without it the next checks would blame Halka.
for i in $(seq 60); do "$python" -c 'import socket; socket.create_connection(("127.0.0.1", 8100), 2)' 2> /dev/null && break; sleep 1; done
echo "The pretend proxy answered after $i tries."
LIMIT=90 check "proxy sets the zone" "203.0.113.7, Tokyo, Japan, Asia/Tokyo" env HALKA_IP_LOOKUP=http://10.0.2.2:8101/ip halka proxy 127.0.0.1:8100:me:secret
check "zone follows the proxy" "Asia/Tokyo" halka shell "getprop persist.sys.timezone"
if halka shell "pm path com.android.chrome" 2> /dev/null | grep -q package; then
  flags=/data/local/tmp/chrome-command-line
  # Visits a page that uses WebRTC, once with Halka's protection and once without, and counts what reached the STUN server.
  visit() {
    halka close com.android.chrome > /dev/null; before=$(grep -c STUN "$out/net.log"); pages=$(grep -c "SITE /result" "$out/net.log")
    halka url "http://10.0.2.2:8101/$1" > /dev/null
    # Chrome was closed a moment ago and sometimes loses the first address it is given, so it is given again.
    for i in $(seq 50); do
      sleep 2; [ "$(grep -c "SITE /result" "$out/net.log")" -gt "$pages" ] && break
      [ $((i % 15)) = 0 ] && { echo "opened again"; halka url "http://10.0.2.2:8101/$1" > /dev/null; }
    done
    echo "pages $(($(grep -c "SITE /result" "$out/net.log") - pages)) stun $(($(grep -c STUN "$out/net.log") - before)) $(grep "SITE /result" "$out/net.log" | tail -n 1)"
  }
  export -f visit; export out
  halka shell "sed -i 's/\$/ --disable-fre --no-first-run --no-default-browser-check/' $flags; cat $flags"
  LIMIT=150 check "WebRTC stays behind the proxy" "pages [1-9][0-9]* stun 0 .*Asia/Tokyo" "$BASH" -c "visit safe"
  halka screenshot "$out/rtc.png"
  halka shell "echo '_ --disable-fre --no-first-run --no-default-browser-check' > $flags"
  LIMIT=150 check "WebRTC leaks without protection (the test can tell)" "pages [1-9][0-9]* stun [1-9]" "$BASH" -c "visit open"
fi
check "wrong login is explained" "" "$BASH" -c "HALKA_IP_LOOKUP=http://10.0.2.2:8101/ip halka proxy 127.0.0.1:8100:me:wrong 2>&1 | grep 'user name or password'"
check "proxy off" "off" halka proxy off
check "no proxy left" "^:0" halka shell "settings get global http_proxy"
kill $net; grep -v STUN "$out/net.log" | sort | uniq -c | sort -rn | head -15
halka timezone Asia/Dhaka
# The real lookup sites, through a proxy without a login.
"$python" -c 'import urllib.request; print(urllib.request.urlopen(urllib.request.Request("https://ipwho.is/", headers={"User-Agent": "curl/8"}), timeout=20).read()[:400])' || true
check rotate "" halka rotate landscape
sleep 3
sleep 3 # the turn is animated
check "screen turned" "mCurrentOrientation=[13]" halka shell "dumpsys display | grep -o 'mCurrentOrientation=[0-3]'"
halka rotate portrait
check fingerprint "" halka fingerprint
check key "" halka key home
check tap "" halka tap 360 700
check swipe "" halka swipe 360 1200 360 500 200
halka key home
if [ -f "$out/app.apk" ]; then
  LIMIT=200 check install "" halka install "$out/app.apk"
  check "app is listed" "org.fdroid.fdroid" halka apps
  check open "" halka open org.fdroid.fdroid
  sleep 5
  halka screenshot "$out/app.png"
  mkdir -p "$out/x" && cp "$out/app.apk" "$out/x/base.apk" && "$python" -m zipfile -c "$out/app.xapk" "$out/x/base.apk"
  LIMIT=200 check "install xapk" "" halka install "$out/app.xapk"
  check close "" halka close org.fdroid.fdroid
fi
echo hello > "$out/note.txt"
check push "" halka push "$out/note.txt"
check "file arrived" hello halka shell "cat /sdcard/Download/note.txt"
check pull "" halka pull /sdcard/Download/note.txt "$out/x"
# Something has to move, or there is nothing to record.
(for _ in $(seq 12); do halka swipe 360 1200 360 500 300; halka key home; done) > /dev/null 2>&1 & mover=$!
check record "\.mp4" halka record 6
kill $mover 2> /dev/null; wait $mover 2> /dev/null
check "url" "" halka url https://example.com
check "still awake after minutes" "mWakefulness=Awake" halka shell "dumpsys power | grep mWakefulness="
LIMIT=310 check "snapshot save" "" halka snapshot save test1
LIMIT=310 check "snapshot list" "test1" halka snapshot list
LIMIT=900 check "snapshot load" "" halka snapshot load test1
LIMIT=310 check "snapshot delete" "" halka snapshot delete test1
cat > "$out/r.gpx" <<<'<gpx><trk><trkseg><trkpt lat="23.81" lon="90.41"/><trkpt lat="23.8103" lon="90.41"/></trkseg></trk></gpx>'
check "gps route" "Moving" halka route "$out/r.gpx" 40
mkdir -p "$HALKA_HOME/macros"; echo '[{"wait":0,"x":0.5,"y":0.8,"down":true},{"wait":60,"x":0.5,"y":0.8,"down":false},{"wait":50,"key":"GoHome"}]' > "$HALKA_HOME/macros/t.json"
check "macro" Done halka macro play t 3
LIMIT=200 check stop Stopped halka stop
LIMIT=300 check "second start (quick), in a pipe" Ready "$BASH" -c "halka start | cat"
check "file survived" hello halka shell "cat /sdcard/Download/note.txt"
halka start > /dev/null & sleep 2
LIMIT=60 check "stop while starting" Stopped halka stop
wait
LIMIT=300 check "third start" Ready halka start
# Another program restarts adb while Halka watches: the phone is healthy and must not be started again.
cp "$HALKA_HOME/run/halka.json" "$out/run-before.json"
timeout 50 halka start --watch > "$out/watch.txt" 2>&1 & watch=$!
for i in 1 2 3 4; do sleep 9; "$HALKA_HOME/sdk/platform-tools/adb" kill-server > /dev/null 2>&1 || true; done
wait $watch
check "watching" Watching cat "$out/watch.txt"
check "healthy phone is left alone" same "$BASH" -c "cmp '$HALKA_HOME/run/halka.json' '$out/run-before.json' && ! grep -q restarted '$out/watch.txt' && echo same"
# The worst case: the engine dies without a word. What was copied since the last stop must still be there.
echo precious > "$out/note2.txt"; halka push "$out/note2.txt" > /dev/null
if [ "${OS:-}" != Windows_NT ]; then pkill -9 qemu-system; else taskkill /F /IM qemu-system-x86_64.exe; fi
sleep 3
LIMIT=640 check "start after a crash" Ready halka start
soon precious halka shell "cat /sdcard/Download/note2.txt"
check "file survived the crash" precious halka shell "cat /sdcard/Download/note2.txt"
soon hello halka shell "cat /sdcard/Download/note.txt"
check "older file too" hello halka shell "cat /sdcard/Download/note.txt"
# Restart and Power off in Android's own menu, while Halka watches.
timeout 700 halka start --watch > "$out/watch2.txt" 2>&1 & watch=$!
sleep 8; cp "$HALKA_HOME/run/halka.json" "$out/run-before.json"
timeout 20 halka shell "svc power reboot" > /dev/null 2>&1; sleep 25
for i in $(seq 30); do [ "$(timeout 20 halka shell "getprop sys.boot_completed" 2> /dev/null | tr -d '\r')" = 1 ] && break; sleep 5; done
check "restart inside Android" same "$BASH" -c "cmp '$HALKA_HOME/run/halka.json' '$out/run-before.json' && ! grep -q restarted '$out/watch2.txt' && echo same"
timeout 20 halka shell "svc power shutdown" > /dev/null 2>&1; sleep 45
# A slow machine takes longer to switch Android off, and may miss the request while it is still busy with the restart.
for i in $(seq 48); do
  halka status 2> /dev/null | grep -q Stopped && break
  [ $((i % 12)) = 0 ] && { echo "Asked again to switch off"; timeout 20 halka shell "svc power shutdown" > /dev/null 2>&1; }
  sleep 5
done
check "power off inside Android" Stopped "$BASH" -c "halka status || true"
for i in $(seq 12); do kill -0 $watch 2> /dev/null || break; sleep 5; done; cat "$out/watch2.txt"
check "it was not started again" fine "$BASH" -c "! grep -q restarted '$out/watch2.txt' && ! kill -0 $watch 2> /dev/null && echo fine"
kill $watch 2> /dev/null; wait $watch 2> /dev/null
LIMIT=640 check "start after power off" Ready halka start
LIMIT=200 check "stop again" Stopped halka stop
LIMIT=200 check clone "halka-2" halka clone halka
# The compiler's helpers from the build step hold memory that two devices need.
dotnet build-server shutdown > /dev/null 2>&1; "$python" -c "import time; time.sleep(3)"
if [ "$type" = light ]; then
LIMIT=900 check "start both" "halka-2: ready" halka start --all
grep -hE "napshot|ERROR" "$HALKA_HOME"/logs/*.log | cut -c1-200
check devices "halka-2 .*running" halka devices
check "clone has the file" hello halka -d halka-2 shell "cat /sdcard/Download/note.txt"
halka -d halka-2 shell "echo changed > /sdcard/Download/note.txt"
check "original is untouched" hello halka shell "cat /sdcard/Download/note.txt"
check "all at once" "\[halka-2\]" halka -d all key home
else
  # Two Google Play devices need more than 8 GB. On such a machine the second must be refused politely; with more, both run.
  if [ "$(awk '/MemTotal/{print int($2/1048576)}' /proc/meminfo)" -lt 12 ]; then second="halka-2: not started. Only"; else second="halka-2: ready"; fi
  LIMIT=900 check "second Play device" "$second" "$BASH" -c "halka start --all; true"
  check "first one keeps running" hello halka shell "cat /sdcard/Download/note.txt"
  LIMIT=200 check "stop first" Stopped halka stop
  LIMIT=700 check "start clone alone" Ready halka -d halka-2 start
  check "clone has the file" hello halka -d halka-2 shell "cat /sdcard/Download/note.txt"
fi
halka -d halka-2 screenshot "$out/clone.png"
free -m | head -2; df -h . | tail -1
halka devices
LIMIT=200 check "stop all" "All devices are stopped" halka stop --all
check "delete clone" Deleted halka delete halka-2
echo "Failed checks: $bad"
exit $((bad > 0))
