export DEBIAN_FRONTEND=noninteractive
gpg --dearmor < /root/winehq.key > /etc/apt/keyrings/winehq-archive.key
curl -sSf -o /etc/apt/sources.list.d/winehq-noble.sources https://dl.winehq.org/wine-builds/ubuntu/dists/noble/winehq-noble.sources
apt-get update && apt-get install -y --install-recommends winehq-stable; echo DONE $?
