import { defineConfig } from 'vitepress'

export default defineConfig({
  title: "JobPilot",
  description: "The ultimate background job management library for .NET",
  head: [
    ['link', { rel: 'icon', href: '/logo.png' }]
  ],
  themeConfig: {
    logo: '/logo.png',
    nav: [
      { text: 'Home', link: '/' },
      { text: 'Guide', link: '/guide/introduction' },
      { text: 'Reference', link: '/reference/' },
      { text: 'NuGet', link: 'https://www.nuget.org/packages/JobPilot' }
    ],
    sidebar: [
      {
        text: 'Introduction',
        items: [
          { text: 'What is JobPilot?', link: '/guide/introduction' },
          { text: 'Getting Started', link: '/guide/getting-started' }
        ]
      },
      {
        text: 'Core Concepts',
        items: [
          { text: 'Configuration', link: '/guide/configuration' },
          { text: 'Job Providers', link: '/guide/providers' },
          { text: 'Recurring Jobs', link: '/guide/recurring-jobs' },
          { text: 'Chain Jobs', link: '/guide/chain-jobs' }
        ]
      },
      {
        text: 'Dashboard',
        items: [
          { text: 'Usage Guide', link: '/guide/dashboard' }
        ]
      },
      {
        text: 'API Reference',
        items: [
          { text: 'Models & Interfaces', link: '/reference/' }
        ]
      }
    ],
    socialLinks: [
      { icon: 'github', link: 'https://github.com/Prashant-Mohania/JobPilot' }
    ],
    footer: {
      message: 'Released under the MIT License.',
      copyright: 'Copyright © 2026-present Prashant Mohania'
    },
    search: {
      provider: 'local'
    }
  }
})
