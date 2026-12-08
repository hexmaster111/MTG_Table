#!/bin/sh
#ment to be run from the MagicTable dir
set -xe

url=https://mtgjson.com/api/v5/AllPrintings.sqlite
curl --create-dirs -O --output-dir ./ $url