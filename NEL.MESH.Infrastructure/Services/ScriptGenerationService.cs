// ---------------------------------------------------------------
// Copyright (c) North East London ICB. All rights reserved.
// ---------------------------------------------------------------

using ADotNet.Clients;
using ADotNet.Models.Pipelines.GithubPipelines.DotNets;
using ADotNet.Models.Pipelines.GithubPipelines.DotNets.Tasks;
using ADotNet.Models.Pipelines.GithubPipelines.DotNets.Tasks.SetupDotNetTaskV5s;

namespace NEL.MESH.Infrastructure.Services
{
    internal class ScriptGenerationService
    {
        private readonly ADotNetClient adotNetClient;

        public ScriptGenerationService() =>
            this.adotNetClient = new ADotNetClient();

        public void GenerateBuildScript(string branchName, string projectName, string dotNetVersion)
        {
            var githubPipeline = new GithubPipeline
            {
                Name = ".Net",

                OnEvents = new Events
                {
                    Push = new PushEvent { Branches = [branchName] },

                    PullRequest = new PullRequestEvent
                    {
                        Types = ["opened", "synchronize", "reopened", "closed"]
                    }
                },

                EnvironmentVariables = new Dictionary<string, string>
                {
                    { "MESHCONFIGURATION__URL", "${{ secrets.MESHCONFIGURATION__URL }}"},
                    { "MESHCONFIGURATION__MAILBOXID", "${{ secrets.MESHCONFIGURATION__MAILBOXID }}"},
                    { "MESHCONFIGURATION__PASSWORD", "${{ secrets.MESHCONFIGURATION__PASSWORD }}"},
                    { "MESHCONFIGURATION__SHAREDKEY", "${{ secrets.MESHCONFIGURATION__SHAREDKEY }}"},
                    { "MESHCONFIGURATION__TLSROOTCERTIFICATES__0", "${{ secrets.MESHCONFIGURATION__TLSROOTCERTIFICATES__0 }}"},
                    { "MESHCONFIGURATION__TLSINTERMEDIATECERTIFICATES__0", "${{ secrets.MESHCONFIGURATION__TLSINTERMEDIATECERTIFICATES__0 }}"},
                    { "MESHCONFIGURATION__CLIENTSIGNINGCERTIFICATE", "${{ secrets.MESHCONFIGURATION__CLIENTSIGNINGCERTIFICATE }}" },
                },

                Jobs = new Dictionary<string, Job>
                {
                    {
                        "build",
                        new Job
                        {
                            Name = "Build",
                            RunsOn = BuildMachines.UbuntuLatest,

                            Steps = new List<GithubTask>
                            {
                                new CheckoutTaskV5
                                {
                                    Name = "Check Out"
                                },

                                new SetupDotNetTaskV5
                                {
                                    Name = "Setup Dot Net Version",

                                    With = new TargetDotNetVersionV5
                                    {
                                        DotNetVersion = dotNetVersion
                                    }
                                },

                                new RestoreTask
                                {
                                    Name = "Restore"
                                },

                                new DotNetBuildTask
                                {
                                    Name = "Build"
                                },

                                new TestTask
                                {
                                    Name = "Unit Tests",

                                    Run = $"dotnet test --project {projectName}.Tests.Unit/" +
                                        $"{projectName}.Tests.Unit.csproj " +
                                        "--no-build --verbosity normal --ignore-exit-code 8"
                                },

                                new TestTask
                                {
                                    Name = "Acceptance Tests",

                                    Run = $"dotnet test --project {projectName}.Tests.Acceptance/" +
                                        $"{projectName}.Tests.Acceptance.csproj " +
                                        "--no-build --verbosity normal --ignore-exit-code 8"
                                }
                            }
                        }
                    },
                    {
                        "add_tag",
                        new TagJobV3(
                            runsOn: BuildMachines.UbuntuLatest,
                            dependsOn: "build",
                            projectRelativePath: $"{projectName}/{projectName}.csproj",
                            branchName: branchName)
                        {
                            Name = "Add Tag and Create Release"
                        }
                    },
                    {
                        "publish",
                        new NugetTrustedPublishingJob(
                            runsOn: BuildMachines.UbuntuLatest,
                            dependsOn: "add_tag",
                            dotNetVersion: dotNetVersion,
                            nugetUser: "${{ secrets.NUGET_USER }}")
                        {
                            Name = "Publish to NuGet"
                        }
                    }
                }
            };

            string buildScriptPath = "../../../../.github/workflows/build.yml";
            string directoryPath = Path.GetDirectoryName(buildScriptPath) ?? string.Empty;

            if (!Directory.Exists(directoryPath))
            {
                Directory.CreateDirectory(directoryPath);
            }

            this.adotNetClient.SerializeAndWriteToFile(
                githubPipeline,
                path: buildScriptPath);
        }

        public void GeneratePrLintScript(string branchName)
        {
            var githubPipeline = new GithubPipeline
            {
                Name = "PR Linter",

                OnEvents = new Events
                {
                    PullRequest = new PullRequestEvent
                    {
                        Types =
                        [
                            "opened",
                            "edited",
                            "synchronize",
                            "reopened",
                            "closed",
                            "labeled",
                            "unlabeled"
                        ],

                        Branches = [branchName]
                    }
                },

                Jobs = new Dictionary<string, Job>
                {
                    {
                        "label",
                        new LabelJobV3(runsOn: BuildMachines.UbuntuLatest)
                        {
                            Name = "Label"
                        }
                    },
                    {
                        "checkReleaseRequirements",
                        CreateCheckReleaseRequirementsJob(dependsOn: "label")
                    },
                    {
                        "requireIssueOrTask",
                        new RequireIssueOrTaskJobV2(excludedAuthors: "dependabot[bot]")
                        {
                            Name = "Require Issue Or Task Association",
                        }
                    },
                    {
                        "setAuthorAsPrAssignee",
                        new SetAuthorAsPrAssigneeJobV2(runsOn: BuildMachines.UbuntuLatest)
                        {
                            Name = "Set Author As PR Assignee",
                        }
                    },
                }
            };

            string buildScriptPath = "../../../../.github/workflows/prLinter.yml";
            string directoryPath = Path.GetDirectoryName(buildScriptPath) ?? string.Empty;

            if (!Directory.Exists(directoryPath))
            {
                Directory.CreateDirectory(directoryPath);
            }

            adotNetClient.SerializeAndWriteToFile(
                adoPipeline: githubPipeline,
                path: buildScriptPath);
        }

        private static Job CreateCheckReleaseRequirementsJob(string dependsOn)
        {
            return new Job
            {
                Name = "Check Release Requirements",
                RunsOn = BuildMachines.UbuntuLatest,
                Needs = [dependsOn],

                If =
                    "${{ !cancelled() && "
                        + "startsWith(github.event.pull_request.title, 'RELEASES:') }}",

                Steps = new List<GithubTask>
                {
                    new GithubTask
                    {
                        Name = "Check Release Title And Labels",
                        Uses = "actions/github-script@v8",

                        With = new Dictionary<string, string>
                        {
                            { "github-token", "${{ secrets.GITHUB_TOKEN }}" },
                            {
                                "script",
                                """
                                const pullRequest = context.payload.pull_request;

                                if (!pullRequest) {
                                  console.log('No pull request context available.');
                                  return;
                                }

                                const releasePrefix = 'RELEASES:';
                                const title = pullRequest.title;

                                if (!title.startsWith(releasePrefix)) {
                                  console.log(`PR title does not start with '${releasePrefix}'. Skipping release checks.`);
                                  return;
                                }

                                const errors = [];
                                const releaseTitlePattern = /^RELEASES:\s{1,2}v\d+\.\d+\.\d+(\.\d+)?$/;

                                if (!releaseTitlePattern.test(title)) {
                                  errors.push(
                                    `PR title '${title}' is invalid. '${releasePrefix}' must be followed by 1 or 2 ` +
                                    `whitespaces and then only a version in the format vX.Y.Z or vX.Y.Z.W ` +
                                    `(e.g. 'RELEASES: v1.2.3' or 'RELEASES: v1.2.4.5'). No other text is allowed.`);
                                }

                                const labels = await github.paginate(github.rest.issues.listLabelsOnIssue, {
                                  owner: context.repo.owner,
                                  repo: context.repo.repo,
                                  issue_number: pullRequest.number,
                                  per_page: 100
                                });

                                const labelNames = labels.map(label => label.name);
                                console.log(`PR labels: ${labelNames.join(', ') || '(none)'}`);

                                if (!labelNames.includes('RELEASES')) {
                                  errors.push(`A '${releasePrefix}' PR must be labelled with 'RELEASES'.`);
                                }

                                if (!labelNames.includes('PROVISION') && !labelNames.includes('CODE')) {
                                  errors.push(
                                    `A '${releasePrefix}' PR must be labelled with at least one of ` +
                                    `'PROVISION' or 'CODE' (both may be applied).`);
                                }

                                if (errors.length > 0) {
                                  errors.forEach(error => core.error(error));
                                  core.setFailed('PR does not meet the release requirements.');
                                  return;
                                }

                                console.log('PR meets the release requirements.');
                                """
                            }
                        }
                    }
                },

                Permissions = new Dictionary<string, string>
                {
                    { "contents", "read" },
                    { "issues", "read" },
                    { "pull-requests", "read" }
                }
            };
        }
    }
}