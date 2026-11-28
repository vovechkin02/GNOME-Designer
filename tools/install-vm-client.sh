#!/usr/bin/env bash
set -euo pipefail
# Run in the Debian WSL client, not the VM. No hypervisor or guest is provisioned.
sudo apt-get update
sudo apt-get install -y python3 libvirt-clients imagemagick
