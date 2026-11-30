#!/bin/bash
# One job of the plugin end-to-end Monte Carlo: $1 = seed, the rest = arguments of plugin_mc.mjs.
# Output: results/plugin/<conditions>_s<seed>.jsonl. Build the runner first:
#   dotnet build -c Release nina/tools/CollimationSCT.SimRunner
# Batch (two seeds, four trials per job, at most 5 parallel, low priority):
#   mkdir -p results/plugin
#   for s in 1 2; do sed "s/^/$s /" experiments/batch/plugin_jobs.txt; done | nice -n 19 ionice -c 3 xargs -P 5 -L 1 experiments/batch/run_plugin_job.sh
cd "$(dirname "$0")/../.."
seed=$1; shift
name=$(echo "$*" | tr ' =' '_-')_s$seed
node experiments/plugin_mc.mjs "$@" seed=$seed trials=4 > results/plugin/$name.jsonl 2> results/plugin/$name.err
