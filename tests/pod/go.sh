cd /root; . env.sh; pkill python3; wineserver -k; sleep 1; rm -rf run; setsid nohup timeout ${T:-170} python3 -u "$@" > o.txt 2>&1 < /dev/null &
