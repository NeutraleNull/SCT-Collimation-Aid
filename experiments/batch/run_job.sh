#!/bin/bash
# One Monte Carlo job of the batch: $1 = seed, the rest = arguments of budget_mc.mjs.
# Output: results/mc/<conditions>_s<seed>.jsonl, donut samples in results/dump/ (for refit.mjs).
# Batch (four seeds, at most 5 parallel, low priority):
#   mkdir -p results/mc results/dump
#   for s in 1 2 5 6; do sed "s/^/$s /" experiments/batch/jobs.txt; done | nice -n 19 ionice -c 3 xargs -P 5 -L 1 experiments/batch/run_job.sh
#   for s in 3 4 7 8; do sed "s/^/$s /" experiments/batch/jobs_near.txt; done | nice -n 19 ionice -c 3 xargs -P 5 -L 1 experiments/batch/run_job.sh
cd "$(dirname "$0")/../.."
seed=$1; shift
name=$(echo "$*" | tr ' =' '_-')_s$seed
node experiments/budget_mc.mjs "$@" seed=$seed trials=3 dump=results/dump/$name.jsonl > results/mc/$name.jsonl 2> results/mc/$name.err
