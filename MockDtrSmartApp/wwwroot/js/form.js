// enableWhen on the page: shows a question only when its conditions hold (the server checks the same rules on save).
// Each field <div> has data-linkid, data-enable-when (JSON: [{question, operator, answer}]), data-enable-behavior
// (all | any) and data-ancestors (linkIds above it: a hidden item hides everything under it).
(function () {
    "use strict";

    var form = document.getElementById("dtr-form");
    if (!form) {
        return;
    }

    // Current answer of a question as the page posts it ("" when not answered)
    function valueOf(linkId) {
        var inputs = form.querySelectorAll("[name='a." + cssEscape(linkId) + "']");
        for (var i = 0; i < inputs.length; i++) {
            var input = inputs[i];
            if (input.type === "radio") {
                if (input.checked) {
                    return input.value;
                }
            } else {
                return input.value;
            }
        }
        return "";
    }

    function cssEscape(text) {
        return text.replace(/(['\\])/g, "\\$1");
    }

    function ruleHolds(rule) {
        var answer = valueOf(rule.question);
        var hasAnswer = answer !== "";
        if (rule.operator === "exists") {
            return hasAnswer === (rule.answer === "true");
        }
        if (rule.operator === "=") {
            return hasAnswer && answer === rule.answer;
        }
        if (rule.operator === "!=") {
            return hasAnswer && answer !== rule.answer;
        }
        return false;
    }

    function ownConditionsHold(field) {
        var json = field.getAttribute("data-enable-when");
        if (!json) {
            return true;
        }
        var rules = JSON.parse(json);
        var any = field.getAttribute("data-enable-behavior") === "any";
        for (var i = 0; i < rules.length; i++) {
            var holds = ruleHolds(rules[i]);
            if (any && holds) {
                return true;
            }
            if (!any && !holds) {
                return false;
            }
        }
        return !any;
    }

    function refresh() {
        var fields = form.querySelectorAll(".field");
        var hidden = {};
        for (var i = 0; i < fields.length; i++) {
            var field = fields[i];
            var ancestors = (field.getAttribute("data-ancestors") || "").split(" ");
            var ancestorHidden = false;
            for (var j = 0; j < ancestors.length; j++) {
                if (ancestors[j] && hidden[ancestors[j]]) {
                    ancestorHidden = true;
                }
            }
            var show = !ancestorHidden && ownConditionsHold(field);
            field.style.display = show ? "" : "none";
            hidden[field.getAttribute("data-linkid")] = !show;
        }
    }

    form.addEventListener("change", refresh);
    form.addEventListener("input", refresh);
    refresh();
})();
