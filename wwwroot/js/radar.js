const profile = document.querySelector("#cv");

if (profile) {
    const navigation = document.querySelectorAll(".navigation a");
    function updateLocation() {
        const section = location.hash === "#cv" || location.hash === "#applications" ? location.hash : "#search";
        for (const link of navigation) {
            if (link.hash === section) link.setAttribute("aria-current", "location");
            else link.removeAttribute("aria-current");
        }
        if (section === "#cv") profile.open = true;
    }

    for (const link of document.querySelectorAll("[data-open-profile]")) {
        link.addEventListener("click", () => { profile.open = true; });
    }

    window.addEventListener("hashchange", updateLocation);
    updateLocation();
}

const results = document.querySelector("[data-search-complete]");
const invalidField = document.querySelector(".input-validation-error");
if (invalidField) {
    invalidField.focus();
} else if (results) {
    results.scrollIntoView();
}
