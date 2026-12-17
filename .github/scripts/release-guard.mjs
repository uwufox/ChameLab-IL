import { setTimeout as sleep } from 'node:timers/promises';
import { pathToFileURL } from 'node:url';

const acquisitionFailure = 'The job was not acquired by Runner of type hosted even after multiple attempts';

export async function inspectRun(run, jobs, getAnnotations, expected) {
    if (run.id !== expected.runId || run.head_sha !== expected.sha ||
        run.head_branch !== 'IL' || run.event !== 'workflow_dispatch' ||
        run.path !== '.github/workflows/il-release.yml') {
        throw new Error('The monitored run does not match the requested IL release.');
    }
    if (run.status !== 'completed') return 'wait';
    if (run.conclusion === 'success') return 'success';
    if (run.conclusion === 'cancelled') return 'cancelled';
    if (run.conclusion !== 'failure') throw new Error(`Unexpected release conclusion: ${run.conclusion}`);

    const failed = jobs.filter(job => job.conclusion !== 'success' && job.conclusion !== 'skipped');
    if (failed.length === 0) throw new Error('The release failed without an identifiable failed job.');
    for (const job of failed) {
        if (!['failure', 'cancelled'].includes(job.conclusion) || job.runner_id !== 0 ||
            !Array.isArray(job.steps) || job.steps.length !== 0) {
            throw new Error(`${job.name} did not fail while waiting for a hosted runner.`);
        }
        const annotations = await getAnnotations(job.id);
        if (!annotations.some(item => item.message === acquisitionFailure) ||
            !annotations.some(item => /capacity constraints/i.test(item.message))) {
            throw new Error(`${job.name} has no confirmed hosted runner capacity error.`);
        }
    }
    return 'retry';
}

export async function checkRelease(api, expected, lastRetried) {
    const run = await api.run(expected.runId);
    if (!Number.isInteger(run.run_attempt) || run.run_attempt < 1) {
        throw new Error('GitHub returned an invalid release attempt number.');
    }
    const jobs = run.status === 'completed' && run.conclusion === 'failure'
        ? await api.jobs(expected.runId) : [];
    const result = await inspectRun(run, jobs, api.annotations, expected);
    if (result === 'retry' && run.run_attempt !== lastRetried) {
        if (run.run_attempt >= 51) throw new Error('GitHub permits at most 50 reruns of one workflow.');
        console.log(`Retrying capacity-limited jobs after attempt ${run.run_attempt}.`);
        await api.retry(expected.runId);
        lastRetried = run.run_attempt;
    }
    return { result, lastRetried };
}

export function createApi(base, repository, token, fetchImpl = fetch) {
    const prefix = `${base}/repos/${repository}`;
    async function request(path, method = 'GET', body) {
        const response = await fetchImpl(`${prefix}${path}`, {
            method,
            headers: {
                Accept: 'application/vnd.github+json',
                Authorization: `Bearer ${token}`,
                'X-GitHub-Api-Version': '2022-11-28',
                'Content-Type': 'application/json',
            },
            body: body === undefined ? undefined : JSON.stringify(body),
        });
        if (!response.ok) throw new Error(`GitHub API ${method} ${path}: ${response.status} ${await response.text()}`);
        return response.status === 204 || response.status === 201 ? null : response.json();
    }
    async function pages(path, property) {
        const results = [];
        for (let page = 1; ; page++) {
            const separator = path.includes('?') ? '&' : '?';
            const response = await request(`${path}${separator}per_page=100&page=${page}`);
            const items = property ? response[property] : response;
            if (!Array.isArray(items)) throw new Error(`Unexpected GitHub API response for ${path}.`);
            results.push(...items);
            if (items.length < 100) return results;
        }
    }
    return {
        run: id => request(`/actions/runs/${id}`),
        jobs: id => pages(`/actions/runs/${id}/jobs?filter=latest`, 'jobs'),
        annotations: id => pages(`/check-runs/${id}/annotations`),
        retry: id => request(`/actions/runs/${id}/rerun-failed-jobs`, 'POST', {}),
        renew: inputs => request('/actions/workflows/il-release-guard.yml/dispatches', 'POST',
            { ref: 'IL', inputs }),
    };
}

async function main() {
    const { GITHUB_API_URL, GITHUB_REPOSITORY, GH_TOKEN, RELEASE_RUN_ID, RELEASE_SHA,
        LAST_RETRIED_ATTEMPT = '0' } = process.env;
    if (!GITHUB_API_URL || !GITHUB_REPOSITORY || !GH_TOKEN ||
        !/^[1-9]\d*$/.test(RELEASE_RUN_ID ?? '') || !/^[a-f0-9]{40}$/.test(RELEASE_SHA ?? '') ||
        !/^\d+$/.test(LAST_RETRIED_ATTEMPT)) {
        throw new Error('Missing or invalid release guard inputs.');
    }
    const api = createApi(GITHUB_API_URL, GITHUB_REPOSITORY, GH_TOKEN);
    const expected = { runId: Number(RELEASE_RUN_ID), sha: RELEASE_SHA };
    if (!Number.isSafeInteger(expected.runId)) throw new Error('Invalid release run ID.');
    let lastRetried = Number(LAST_RETRIED_ATTEMPT);
    const deadline = Date.now() + 5 * 60 * 60 * 1000;

    while (Date.now() < deadline) {
        const { result, lastRetried: updated } = await checkRelease(api, expected, lastRetried);
        lastRetried = updated;
        if (result === 'success' || result === 'cancelled') {
            console.log(`Release ${result}; stopping the guard.`);
            return;
        }
        await sleep(60_000);
    }

    console.log('Continuing release monitoring in a new guard run.');
    await api.renew({
        run_id: RELEASE_RUN_ID,
        head_sha: RELEASE_SHA,
        last_retried_attempt: String(lastRetried),
    });
}

if (process.argv[1] && import.meta.url === pathToFileURL(process.argv[1]).href) {
    main().catch(error => {
        console.error(`::error::Release guard stopped: ${error.message}`);
        process.exitCode = 1;
    });
}
