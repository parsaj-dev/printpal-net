#!/usr/bin/env bash
# Local dev helper: run the .NET 8 SDK from nixpkgs (no global install needed).
exec nix shell nixpkgs#dotnet-sdk_8 -c dotnet "$@"
