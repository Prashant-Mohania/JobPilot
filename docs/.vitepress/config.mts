import { defineConfig } from 'vitepress'

export default defineConfig({
  title: "JobPilot",
  description: "A secure dashboard and REST API for .NET background jobs: OpenTicker, Quartz.NET and Hangfire.",
  head: [
    ['link', { rel: 'icon', type: 'image/svg+xml', href: '/logo.svg' }]
  ],
  themeConfig: {
    logo: '/logo.svg',
    nav: [
      { text: 'Guide', link: '/guide/introduction' },
      { text: 'REST API', link: '/reference/api' },
      { text: 'Extending', link: '/reference/' }
    ],
    sidebar: [
      {
        text: 'Introduction',
        items: [
          { text: 'What is JobPilot?', link: '/guide/introduction' },
          { text: 'Getting started', link: '/guide/getting-started' },
          { text: 'Configuration', link: '/guide/configuration' }
        ]
      },
      {
        text: 'Access',
        items: [
          { text: 'Sign-in and security', link: '/guide/security' }
        ]
      },
      {
        text: 'Schedulers',
        items: [
          { text: 'OpenTicker', link: '/guide/openticker' },
          { text: 'Quartz.NET', link: '/guide/quartz' },
          { text: 'Hangfire', link: '/guide/hangfire' }
        ]
      },
      {
        text: 'Jobs',
        items: [
          { text: 'Recurring jobs', link: '/guide/recurring-jobs' },
          { text: 'Chains', link: '/guide/chain-jobs' }
        ]
      },
      {
        text: 'Dashboard',
        items: [
          { text: 'Using the dashboard', link: '/guide/dashboard' }
        ]
      },
      {
        text: 'Reference',
        items: [
          { text: 'REST API', link: '/reference/api' },
          { text: 'Writing a provider', link: '/reference/' }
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
