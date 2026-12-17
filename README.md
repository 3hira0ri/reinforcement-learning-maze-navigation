# Reinforcement Learning for Autonomous Maze Navigation

![Unity](https://img.shields.io/badge/Unity-6-000000?logo=unity)
![C#](https://img.shields.io/badge/C%23-512BD4)
![Python](https://img.shields.io/badge/Python-3776AB?logo=python&logoColor=white)
![ML-Agents](https://img.shields.io/badge/Unity-ML--Agents-blue)
![PPO](https://img.shields.io/badge/Algorithm-PPO-orange)

## Overview

This project explores reinforcement learning for autonomous
navigation in procedurally generated mazes using Unity
and the ML-Agents toolkit.

Originally developed as an engineering thesis, the project
focuses on training an AI agent to navigate unfamiliar
environments and reach a target without relying on
predefined navigation paths.

The agent learns through interaction with its environment
using Proximal Policy Optimization (PPO).

## Key Features

- Procedural maze generation
- Autonomous agent navigation
- Reinforcement learning using PPO
- Raycast-based environmental perception
- Custom reward shaping
- Unity-based simulation and training environment
- Integration with Unity ML-Agents

## Technologies

| Technology | Purpose |
| --- | --- |
| Unity 6 | Simulation environment |
| C# | Environment and agent implementation |
| Python | Reinforcement learning training |
| Unity ML-Agents | Training framework |
| PPO | Policy optimization |

## How It Works

1. A maze environment is procedurally generated.
2. The agent observes its surroundings using raycasts.
3. An action is selected based on the current policy.
4. The environment evaluates the action and returns a reward.
5. PPO updates the agent's policy using collected experience.
6. The process repeats across multiple training episodes.

The goal is to learn navigation behavior that is not limited
to a single maze configuration.

## Reinforcement Learning Approach

### Policy Optimization

The project uses Proximal Policy Optimization (PPO)
to train the agent through repeated interactions with
the simulation environment.

### Environmental Perception

Raycast-based observations provide information about
the agent's surroundings and support navigation decisions.

### Reward Shaping

A custom reward mechanism encourages desirable navigation
behavior and discourages undesirable actions without
explicitly defining the correct path.

### Procedural Generation

Procedurally generated mazes introduce variation into
the environment, allowing the agent to learn navigation
strategies rather than memorize a fixed layout.

## Project Structure

    thesis/
    ├── Assets/           # Scripts, scenes and Unity assets
    ├── Packages/         # Unity package dependencies
    ├── ProjectSettings/  # Unity project configuration
    └── .gitignore

## Getting Started

### Requirements

- Unity Hub
- Unity Editor 6
- Git
- Python and a compatible ML-Agents training environment

### Installation

Clone the repository:

```bash
git clone https://github.com/3hira0ri/thesis.git
```

1. Open Unity Hub.
2. Add the cloned repository as an existing project.
3. Use the Unity version specified in
   `ProjectSettings/ProjectVersion.txt`.
4. Allow Unity to resolve package dependencies.
5. Open the simulation scene.

Reproducing the training process requires additional
training configuration and a compatible ML-Agents
Python environment.

## Project Objectives

- Investigate reinforcement learning for autonomous navigation.
- Explore the impact of environmental observations and rewards.
- Train agents in procedurally generated environments.
- Explore generalization across different maze layouts.
