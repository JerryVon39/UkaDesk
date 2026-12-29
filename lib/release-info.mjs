const owner = 'JerryVon39';
const repositoryId = 1451638341;
const names = ['UkaDesk', 'TIARA'];
const pageFor = name => `https://github.com/${owner}/${name}/releases`;
export const RELEASE_PAGE = pageFor(names[0]);
const versionPattern = /^v(0|[1-9]\d{0,5})\.(0|[1-9]\d{0,5})\.(0|[1-9]\d{0,5})$/;

export function releaseInfo(release, installed, repository = names[0]) {
  const version = /^v/.test(release?.tag_name) ? release.tag_name : 'v' + release?.tag_name;
  const latestParts = versionPattern.exec(version)?.slice(1).map(Number);
  const installedParts = versionPattern.exec('v' + installed)?.slice(1).map(Number);
  if (!latestParts || !installedParts || release.draft || release.prerelease || !names.includes(repository))
    throw new Error('无法识别正式发行版本');
  const page = pageFor(repository);
  const url = page + '/tag/' + version;
  if (release.html_url != null && release.html_url !== url) throw new Error('GitHub 发行来源不匹配');
  const firstChange = latestParts.findIndex((part, i) => part !== installedParts[i]);
  const uploads = Array.isArray(release.assets) ? release.assets : [];
  const assets = [];
  for (const kind of ['portable', 'ssp']) {
    // A repository rename updates GitHub's download URLs, but not the names of old ZIPs.
    for (const prefix of names) {
      const name = `${prefix}-${kind}-${version.slice(1)}.zip`;
      const download = page + '/download/' + version + '/' + name;
      const asset = uploads.find(item => item?.name === name && item.browser_download_url === download &&
        item.state === 'uploaded' && typeof item.digest === 'string' && /^sha256:[a-f\d]{64}$/i.test(item.digest));
      if (!asset) continue;
      assets.push({ kind, name, url: download, size: Number.isSafeInteger(asset.size) && asset.size > 0 ? asset.size : null,
        sha256: asset.digest.slice(7).toLowerCase() });
      break;
    }
  }
  return { installed, available: version.slice(1), update: firstChange >= 0 && latestParts[firstChange] > installedParts[firstChange],
    url, assets };
}

export function sspSnapshotWindow(from) {
  return { from, to: new Date(Date.parse(from) + 6 * 86400000).toISOString().slice(0, 10) };
}

export async function publicRelease(installed, fetchRelease = fetch) {
  const options = {
    signal: AbortSignal.timeout(6500), redirect: 'error', headers: {
      Accept: 'application/vnd.github+json',
      'X-GitHub-Api-Version': '2022-11-28',
      'User-Agent': 'UkaDesk/' + installed,
    },
  };
  async function request(url, optional = false) {
    const response = await fetchRelease(url, options);
    if (response.ok) return response.json();
    if ([403, 429].includes(response.status)) throw new Error('GitHub 暂时限制查询频率');
    if (response.status === 404 && optional) return undefined;
    if (response.status === 404) throw new Error('GitHub 未返回正式发行版');
    throw new Error('GitHub 暂时无法返回发行信息');
  }
  for (const name of names) {
    const base = `https://api.github.com/repos/${owner}/${name}`;
    const repo = await request(base, name === names[0]);
    if (repo === undefined) continue;
    if (repo?.id !== repositoryId || repo.full_name !== owner + '/' + name || repo.owner?.login !== owner)
      throw new Error('GitHub 仓库身份不匹配');
    const latest = await request(base + '/releases/latest');
    if (typeof latest?.html_url !== 'string') throw new Error('GitHub 发行来源不匹配');
    return releaseInfo(latest, installed, name);
  }
  throw new Error('GitHub 未返回正式发行版');
}
