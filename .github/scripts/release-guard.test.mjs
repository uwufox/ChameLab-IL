import assert from 'node:assert/strict';
import test from 'node:test';
import { checkRelease, createApi } from './release-guard.mjs';

const expected = { runId: 123, sha: 'a'.repeat(40) };
const release = {
    id: 123,
    head_sha: expected.sha,
    head_branch: 'IL',
    event: 'workflow_dispatch',
    path: '.github/workflows/il-release.yml',
    status: 'completed',
    conclusion: 'failure',
    run_attempt: 2,
};
const capacityJob = { id: 10, name: 'macOS', conclusion: 'cancelled', runner_id: 0, steps: [] };
const capacityAnnotations = [
    { message: 'The job was not acquired by Runner of type hosted even after multiple attempts' },
    { message: 'Due to capacity constraints, jobs targeting macOS arm64 runners may experience longer queue times.' },
];

function fakeApi(run = release, jobs = [capacityJob], annotations = capacityAnnotations) {
    const retries = [];
    return {
        retries,
        run: async () => run,
        jobs: async () => jobs,
        annotations: async () => annotations,
        retry: async id => { retries.push(id); },
    };
}

test('retries only capacity-limited jobs and does not repeat the same attempt', async () => {
    const api = fakeApi();
    assert.deepEqual(await checkRelease(api, expected, 0), { result: 'retry', lastRetried: 2 });
    assert.deepEqual(api.retries, [123]);
    assert.deepEqual(await checkRelease(api, expected, 2), { result: 'retry', lastRetried: 2 });
    assert.deepEqual(api.retries, [123]);
});

test('waits for the release and stops on success or manual cancellation', async () => {
    for (const [status, conclusion, result] of [
        ['in_progress', null, 'wait'],
        ['completed', 'success', 'success'],
        ['completed', 'cancelled', 'cancelled'],
    ]) {
        const api = fakeApi({ ...release, status, conclusion });
        assert.equal((await checkRelease(api, expected, 0)).result, result);
        assert.deepEqual(api.retries, []);
    }
});

test('does not retry a real test failure alongside a runner shortage', async () => {
    for (const conclusion of ['failure', 'timed_out', 'action_required']) {
        const api = fakeApi(release, [capacityJob, {
            id: 11, name: 'tests', conclusion, runner_id: 42, steps: [{}],
        }]);
        await assert.rejects(checkRelease(api, expected, 0), /did not fail while waiting/);
        assert.deepEqual(api.retries, []);
    }
});

test('retries multiple capacity failures while ignoring successful and skipped jobs', async () => {
    const api = fakeApi(release, [
        capacityJob,
        { ...capacityJob, id: 12, name: 'another runner' },
        { id: 13, conclusion: 'success' },
        { id: 14, conclusion: 'skipped' },
    ]);
    assert.equal((await checkRelease(api, expected, 0)).result, 'retry');
    assert.deepEqual(api.retries, [123]);
});

test('requires explicit capacity annotations and an unallocated runner', async () => {
    for (const [jobs, annotations] of [
        [[capacityJob], []],
        [[capacityJob], [capacityAnnotations[0]]],
        [[{ ...capacityJob, runner_id: 42 }], capacityAnnotations],
        [[{ ...capacityJob, steps: [{}] }], capacityAnnotations],
    ]) {
        const api = fakeApi(release, jobs, annotations);
        await assert.rejects(checkRelease(api, expected, 0));
        assert.deepEqual(api.retries, []);
    }
});

test('rejects mismatched runs and reports GitHub API errors', async () => {
    for (const mismatch of [
        { head_sha: 'b'.repeat(40) },
        { head_branch: 'main' },
        { event: 'push' },
        { path: '.github/workflows/other.yml' },
    ]) {
        const wrong = fakeApi({ ...release, ...mismatch });
        await assert.rejects(checkRelease(wrong, expected, 0), /does not match/);
        assert.deepEqual(wrong.retries, []);
    }
    const broken = fakeApi();
    broken.annotations = async () => { throw new Error('API unavailable'); };
    await assert.rejects(checkRelease(broken, expected, 0), /API unavailable/);
    assert.deepEqual(broken.retries, []);
});

test('stops at the GitHub rerun limit', async () => {
    const api = fakeApi({ ...release, run_attempt: 51 });
    await assert.rejects(checkRelease(api, expected, 0), /50 reruns/);
    assert.deepEqual(api.retries, []);
});

test('uses the GitHub API to inspect jobs and retry only failed jobs', async () => {
    const calls = [];
    const api = createApi('https://api.example.test', 'owner/repo', 'test-token', async (url, options) => {
        calls.push({ url, options });
        if (url.endsWith('/actions/runs/123')) return Response.json(release);
        if (url.includes('/actions/runs/123/jobs?')) return Response.json({ jobs: [capacityJob] });
        if (url.includes('/check-runs/10/annotations?')) return Response.json(capacityAnnotations);
        if (url.endsWith('/actions/runs/123/rerun-failed-jobs')) return new Response(null, { status: 201 });
        throw new Error(`Unexpected request: ${url}`);
    });
    await checkRelease(api, expected, 0);
    assert.match(calls[1].url, /filter=latest/);
    assert.equal(calls.at(-1).options.method, 'POST');
    assert.equal(calls.at(-1).url, 'https://api.example.test/repos/owner/repo/actions/runs/123/rerun-failed-jobs');
});

test('reports API failures instead of treating them as capacity errors', async () => {
    const api = createApi('https://api.example.test', 'owner/repo', 'test-token',
        async () => new Response('forbidden', { status: 403 }));
    await assert.rejects(checkRelease(api, expected, 0), /403 forbidden/);
});

test('paginates job results and passes monitoring state to the next guard', async () => {
    const calls = [];
    const api = createApi('https://api.example.test', 'owner/repo', 'test-token', async (url, options) => {
        calls.push({ url, options });
        const page = new URL(url).searchParams.get('page');
        if (page === '1') return Response.json({ jobs: Array.from({ length: 100 }, (_, id) => ({ id })) });
        if (page === '2') return Response.json({ jobs: [{ id: 100 }] });
        return new Response(null, { status: 204 });
    });
    assert.equal((await api.jobs(123)).length, 101);
    await api.renew({ run_id: '123', head_sha: expected.sha, last_retried_attempt: '2' });
    const request = calls.at(-1);
    assert.match(request.url, /il-release-guard\.yml\/dispatches$/);
    assert.deepEqual(JSON.parse(request.options.body), {
        ref: 'IL',
        inputs: { run_id: '123', head_sha: expected.sha, last_retried_attempt: '2' },
    });
});
