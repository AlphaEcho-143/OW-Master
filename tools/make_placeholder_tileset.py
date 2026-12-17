#!/usr/bin/env python3
"""Generates the PLACEHOLDER tileset. This is now a shortcut for `python tools/make_tileset.py placeholder`; see make_tileset.py."""
import os
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import make_tileset  # noqa: E402

if __name__ == "__main__":
    sys.exit(make_tileset.main(["placeholder"]))
