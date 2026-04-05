---
layout: home

hero:
  name: "JobPilot"
  text: "The Ultimate .NET Job Manager"
  tagline: "A unified interface for background jobs, recurring tasks, and job chains."
  image:
    src: /logo.png
    alt: JobPilot Logo
  actions:
    - theme: brand
      text: Get Started
      link: /guide/introduction
    - theme: alt
      text: View on GitHub
      link: https://github.com/Prashant-Mohania/JobPilot
    - theme: alt
      text: NuGet Package
      link: https://www.nuget.org/packages/JobPilot

features:
  - title: 🚀 Unified Management
    details: Manage background jobs from multiple providers (TickerQ, Hangfire, etc.) through a single, clean API.
  - title: 🔄 Recurring & Chain Jobs
    details: Create complex job workflows with scheduled execution and chained job dependencies easily.
  - title: 📊 Real-time Dashboard
    details: Monitor job status, triggering, and history with our premium built-in Blazor dashboard.
---

## Visual Tour

Explore the premium management interface designed for clarity and control.

::: info
### Modern Dashboard Overview
A high-level view of your system health, job execution trends, and active job status counts.
![Dashboard Overview](/images/dashboard_main.webp)
:::

::: tip
### Efficient Job Management
Monitor and manage all background tasks in real-time with detailed status indicators and quick actions.
![Job List](/images/job_list.webp)
:::

::: warning
### Complex Workflow Pipelines
Visualize and manage job sequences directly from the dashboard to ensure smooth business processes.
![Chain Jobs](/images/chain_jobs.webp)
:::

<style>
:root {
  --vp-home-hero-name-color: transparent;
  --vp-home-hero-name-background: -webkit-linear-gradient(120deg, #bd34fe 30%, #41d1ff);
}

.VPHome {
  padding-bottom: 80px;
}

h2 {
  text-align: center;
  margin-top: 60px;
  margin-bottom: 40px;
  font-size: 2.5rem;
  font-weight: bold;
}

img {
  border-radius: 12px;
  margin: 20px 0;
  box-shadow: 0 10px 30px rgba(0,0,0,0.2);
  transition: transform 0.3s ease;
}

img:hover {
  transform: scale(1.02);
}

.dark img {
  box-shadow: 0 10px 30px rgba(0,0,0,0.6);
}
</style>
