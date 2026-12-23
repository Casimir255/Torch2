pipeline {
    agent any

    options {
        // Builds share the cached game files.
        disableConcurrentBuilds()
        buildDiscarder(logRotator(numToKeepStr: '20', artifactNumToKeepStr: '5'))
        timeout(time: 2, unit: 'HOURS')
    }

    parameters {
        // For a branch with a password: 'some_private_branch password'
        string(name: 'SE_BETA_BRANCH', defaultValue: '', description: 'Steam beta branch for SE Dedicated Server (leave empty for stable)')
    }

    stages {
        stage('Build, test and package') {
            // The repository is public, and a pull request's code could do anything on this machine.
            when { not { changeRequest() } }
            steps {
                // The cache is outside of the workspace, so the game is only downloaded once.
                powershell '''
                    & .\\Build.ps1 -Version "1.0.0.$env:BUILD_NUMBER" -GameCache "$env:JENKINS_HOME\\caches\\ignite-se" -GameBranch "$env:SE_BETA_BRANCH"
                '''
            }
            post {
                always {
                    archiveArtifacts artifacts: 'Output/**', allowEmptyArchive: true
                }
            }
        }
    }
}
