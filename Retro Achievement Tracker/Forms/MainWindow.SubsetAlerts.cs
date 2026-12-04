using Retro_Achievement_Tracker.Controllers;
using Retro_Achievement_Tracker.Models;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace Retro_Achievement_Tracker
{
    // The Alerts > Subset tab (issue #43): a separate look for achievements from bonus, specialty and exclusive sets.
    // Built in code, copying the Achievement tab's controls after the Designer has scaled them, so it lines up with
    // that tab at any display scaling and keeps the Designer file out of the change.
    public partial class MainWindow
    {
        private void CreateSubsetAlertTab()
        {
            AlertsController alerts = AlertsController.Instance;
            TabPage tab = new TabPage("Subset") { BackColor = tabPage1.BackColor, Padding = tabPage1.Padding };

            // Like the Achievement tab, Play is only there while the style is on: off, subset unlocks use the core style.
            Button play = CopyButton(alertsPlayAchievementButton, "Play");
            play.Name = "alertsPlaySubsetButton";
            play.Click += (s, e) => PlaySubsetAlert();
            play.Enabled = alerts.SubsetAlertEnabled;

            CheckBox enable = CopyCheckBox(alertsAchievementEnableCheckbox, "Enable", alerts.SubsetAlertEnabled);
            enable.Name = "alertsSubsetEnableCheckbox";
            enable.CheckedChanged += (s, e) => play.Enabled = alerts.SubsetAlertEnabled = enable.Checked;

            CheckBox custom = CopyCheckBox(alertsCustomAchievementEnableCheckbox, "Custom", alerts.CustomSubsetEnabled);
            custom.Name = "alertsCustomSubsetEnableCheckbox";
            custom.CheckedChanged += (s, e) =>
            {
                if (custom.Checked && !File.Exists(alerts.CustomSubsetFile))
                    SelectCustomSubsetFile();

                // Cancelling the file dialog leaves custom off, checkbox included.
                alerts.CustomSubsetEnabled = custom.Checked && File.Exists(alerts.CustomSubsetFile);
                custom.Checked = alerts.CustomSubsetEnabled;
            };

            Panel body = new Panel { Bounds = alertsCustomAchievementPanel.Bounds };
            body.Controls.Add(new Label { Bounds = label130.Bounds, Font = label130.Font, ForeColor = label130.ForeColor, Text = "Subset" });
            body.Controls.Add(new PictureBox { Bounds = pictureBox13.Bounds, BackColor = pictureBox13.BackColor });

            PictureBox color = new PictureBox { Name = "alertsSubsetTitleColorPictureBox", BorderStyle = BorderStyle.Fixed3D, Cursor = Cursors.Hand, BackColor = ColorTranslator.FromHtml(alerts.SubsetTitleColor) };
            color.Click += (s, e) =>
            {
                if (colorDialog1.ShowDialog() == DialogResult.OK)
                {
                    alerts.SubsetTitleColor = MediaHelper.HexConverter(colorDialog1.Color);
                    color.BackColor = colorDialog1.Color;
                }
            };
            // The colour row sits where the Achievement tab has its Field/Value header, laid out like the rows below.
            Panel colorRow = CopyRow(panel79, "Title Colour", color);
            colorRow.Location = panel78.Location;
            color.Width = color.Height;
            body.Controls.Add(colorRow);

            body.Controls.Add(CopyRow(panel79, "X position", Number(-2000, 2000, 0, alerts.CustomSubsetX, v => alerts.CustomSubsetX = (int)v)));
            body.Controls.Add(CopyRow(panel82, "Y position", Number(-2000, 2000, 0, alerts.CustomSubsetY, v => alerts.CustomSubsetY = (int)v)));
            body.Controls.Add(CopyRow(panel81, "Scale", Number(0.01m, 5, 2, alerts.CustomSubsetScale, v => alerts.CustomSubsetScale = v)));
            body.Controls.Add(CopyRow(panel80, "Animate In Time", Number(300, 100000, 0, alerts.CustomSubsetInTime, v => alerts.CustomSubsetInTime = (int)v)));
            body.Controls.Add(CopyRow(panel83, "Animate In Duration", Number(50, 10000, 0, alerts.CustomSubsetInSpeed, v => alerts.CustomSubsetInSpeed = (int)v)));
            body.Controls.Add(CopyRow(panel84, "Animate In Direction", Direction(alerts.SubsetAnimationIn, v => alerts.SubsetAnimationIn = v)));
            body.Controls.Add(CopyRow(panel87, "Animate Out Time", Number(300, 100000, 0, alerts.CustomSubsetOutTime, v => alerts.CustomSubsetOutTime = (int)v)));
            body.Controls.Add(CopyRow(panel86, "Animate Out Duration", Number(50, 10000, 0, alerts.CustomSubsetOutSpeed, v => alerts.CustomSubsetOutSpeed = (int)v)));
            body.Controls.Add(CopyRow(panel85, "Animate Out Direction", Direction(alerts.SubsetAnimationOut, v => alerts.SubsetAnimationOut = v)));

            Button file = CopyButton(alertsSelectCustomAchievementFileButton, "File");
            file.Name = "alertsSelectCustomSubsetFileButton";
            file.Click += (s, e) => SelectCustomSubsetFile();
            body.Controls.Add(file);

            tab.Controls.AddRange(new Control[] { enable, play, custom, body });
            alertTabControl.TabPages.Add(tab);
        }

        private void SelectCustomSubsetFile()
        {
            if (openFileDialog1.ShowDialog() == DialogResult.OK)
                AlertsController.Instance.CustomSubsetFile = openFileDialog1.FileName;
        }

        // The latest subset unlock of the current game, or a stand-in when there is none.
        private void PlaySubsetAlert()
        {
            Achievement latest = Tracker.AllAchievements.Where(x => x.IsSubset && x.DateEarned.HasValue).OrderBy(x => x.DateEarned).LastOrDefault();
            Achievement achievement = latest != null ? (Achievement)latest.Clone() : new Achievement
            {
                Title = "Subset Alert",
                Description = "This is how achievements from bonus and specialty sets will look.",
                BadgeUri = "https://retroachievements.org/Badge/49987.png",
                Points = 5,
                SetType = "bonus",
                SetTitle = "Subset"
            };

            AlertsController.Instance.EnqueueAchievementNotifications(new List<Achievement> { achievement });
            StreamLabelController.Instance.EnqueueAlert(achievement);
        }

        // A row like `template` (a label and an input), with this text and input.
        private static Panel CopyRow(Panel template, string text, Control input)
        {
            Panel row = new Panel { Bounds = template.Bounds, BackColor = template.BackColor };
            Label label = template.Controls.OfType<Label>().OrderBy(x => x.Left).First();
            Control slot = template.Controls.Cast<Control>().OrderBy(x => x.Left).Last();

            row.Controls.Add(new Label { Bounds = label.Bounds, Font = label.Font, ForeColor = label.ForeColor, BackColor = Color.Transparent, Text = text });
            input.Bounds = slot.Bounds;
            row.Controls.Add(input);
            return row;
        }

        private NumericUpDown Number(decimal min, decimal max, int decimals, decimal value, Action<decimal> save)
        {
            NumericUpDown number = new NumericUpDown
            {
                Minimum = min,
                Maximum = max,
                DecimalPlaces = decimals,
                Increment = decimals > 0 ? 0.01m : 1,
                Value = Math.Min(max, Math.Max(min, value)),
                BorderStyle = BorderStyle.None,
                BackColor = alertsCustomAchievementXNumericUpDown.BackColor,
                ForeColor = alertsCustomAchievementXNumericUpDown.ForeColor,
                Font = alertsCustomAchievementXNumericUpDown.Font
            };
            number.ValueChanged += (s, e) => save(number.Value);
            return number;
        }

        private ComboBox Direction(AnimationDirection value, Action<AnimationDirection> save)
        {
            ComboBox combo = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList,
                BackColor = alertsCustomAchievementAnimationInComboBox.BackColor,
                ForeColor = alertsCustomAchievementAnimationInComboBox.ForeColor,
                Font = alertsCustomAchievementAnimationInComboBox.Font
            };
            combo.Items.AddRange(Enum.GetValues(typeof(AnimationDirection)).Cast<object>().ToArray());
            combo.SelectedItem = value;
            combo.SelectedIndexChanged += (s, e) => save((AnimationDirection)combo.SelectedItem);
            return combo;
        }

        private static CheckBox CopyCheckBox(CheckBox template, string text, bool value)
        {
            return new CheckBox { Bounds = template.Bounds, Font = template.Font, ForeColor = template.ForeColor, Text = text, Checked = value };
        }

        private static Button CopyButton(Button template, string text)
        {
            Button button = new Button
            {
                Bounds = template.Bounds,
                Font = template.Font,
                ForeColor = template.ForeColor,
                BackColor = template.BackColor,
                FlatStyle = template.FlatStyle,
                UseVisualStyleBackColor = false,
                Text = text
            };
            button.FlatAppearance.BorderColor = template.FlatAppearance.BorderColor;
            return button;
        }
    }
}
