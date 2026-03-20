window.jobpilotTheme = {
    get: function () {
        var value = localStorage.getItem("jobpilot-theme");
        return !value || value === "dark";
    },
    set: function (isDark) {
        localStorage.setItem("jobpilot-theme", isDark ? "dark" : "light");
    },
    apply: function (isDark) {
        // no-op: FluentDesignTheme handles all dark/light mode styling
    }
};

window.jobpilotPreferences = {
    getTimeZone: function () {
        return localStorage.getItem("jobpilot-timezone");
    },
    setTimeZone: function (timeZoneId) {
        if (!timeZoneId) {
            localStorage.removeItem("jobpilot-timezone");
            return;
        }

        localStorage.setItem("jobpilot-timezone", timeZoneId);
    }
};
