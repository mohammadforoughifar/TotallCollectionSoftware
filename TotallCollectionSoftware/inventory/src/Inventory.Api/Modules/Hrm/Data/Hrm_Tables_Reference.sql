-- =============================================================================
-- فهرست مرجع ۱۶۰ جدول SQL ماژول مستقل «منابع انسانی پیشرفته (HRM)»
-- پیشوند یکتا: Hrm_  (هیچ ماژول دیگری در دیتابیس پیشوند Hrm_ ندارد)
-- =============================================================================

-- ۱) مشاهدهٔ تمام جداول این ماژول و تعداد رکوردهای هر جدول در SQL Server (SSMS):
SELECT
    t.name AS TableName,
    LEFT(t.name, 7) AS PhasePrefix,
    SUM(p.rows) AS [RowCount]
FROM sys.tables t
INNER JOIN sys.partitions p ON t.object_id = p.object_id AND p.index_id IN (0, 1)
WHERE t.name LIKE 'Hrm\_%' ESCAPE '\'
GROUP BY t.name
ORDER BY t.name;

-- ۲) مشاهدهٔ تمام جداول این ماژول در SQLite:
-- SELECT name FROM sqlite_master WHERE type = 'table' AND name LIKE 'Hrm_%' ORDER BY name;

-- =============================================================================
-- تفکیک ۱۶۰ جدول به تفکیک ۱۶ فاز:
-- =============================================================================
-- فاز 01 — پایه و سازمان (Hrm_BAS_* | 10 جدول):
--   Hrm_BAS_Company
--   Hrm_BAS_Branch
--   Hrm_BAS_OrgUnit
--   Hrm_BAS_Grade
--   Hrm_BAS_Position
--   Hrm_BAS_Locale
--   Hrm_BAS_CalendarSetting
--   Hrm_BAS_CalendarDay
--   Hrm_BAS_Holiday
--   Hrm_BAS_Lookup

-- فاز 02 — پرسنل و پرونده (Hrm_EMP_* | 10 جدول):
--   Hrm_EMP_Person
--   Hrm_EMP_Employment
--   Hrm_EMP_Contact
--   Hrm_EMP_Education
--   Hrm_EMP_Experience
--   Hrm_EMP_Bank
--   Hrm_EMP_Insurance
--   Hrm_EMP_Document
--   Hrm_EMP_Family
--   Hrm_EMP_StatusLog

-- فاز 03 — حضور و کارکرد (Hrm_ATT_* | 10 جدول):
--   Hrm_ATT_Shift
--   Hrm_ATT_ShiftDay
--   Hrm_ATT_Assignment
--   Hrm_ATT_Punch
--   Hrm_ATT_Daily
--   Hrm_ATT_Monthly
--   Hrm_ATT_LeaveType
--   Hrm_ATT_LeaveBalance
--   Hrm_ATT_LeaveRequest
--   Hrm_ATT_Exception

-- فاز 04 — حقوق و دستمزد (Hrm_PAY_* | 10 جدول):
--   Hrm_PAY_Period
--   Hrm_PAY_Setting
--   Hrm_PAY_TaxBracket
--   Hrm_PAY_Component
--   Hrm_PAY_EmployeeComponent
--   Hrm_PAY_Payslip
--   Hrm_PAY_PayslipLine
--   Hrm_PAY_Loan
--   Hrm_PAY_LoanInstallment
--   Hrm_PAY_Adjustment

-- فاز 05 — ارزیابی عملکرد (Hrm_PRF_* | 10 جدول):
--   Hrm_PRF_Cycle
--   Hrm_PRF_Template
--   Hrm_PRF_Criterion
--   Hrm_PRF_Goal
--   Hrm_PRF_Evaluation
--   Hrm_PRF_Score
--   Hrm_PRF_Competency
--   Hrm_PRF_PersonCompetency
--   Hrm_PRF_Review
--   Hrm_PRF_Plan

-- فاز 06 — آموزش و توسعه (Hrm_LMS_* | 10 جدول):
--   Hrm_LMS_Category
--   Hrm_LMS_Instructor
--   Hrm_LMS_Course
--   Hrm_LMS_Session
--   Hrm_LMS_Enrollment
--   Hrm_LMS_Attendance
--   Hrm_LMS_Exam
--   Hrm_LMS_ExamResult
--   Hrm_LMS_Skill
--   Hrm_LMS_Plan

-- فاز 07 — رفاه و خدمات (Hrm_WEL_* | 10 جدول):
--   Hrm_WEL_Package
--   Hrm_WEL_Item
--   Hrm_WEL_Rule
--   Hrm_WEL_Entitlement
--   Hrm_WEL_Request
--   Hrm_WEL_Approval
--   Hrm_WEL_Payment
--   Hrm_WEL_Route
--   Hrm_WEL_Transport
--   Hrm_WEL_Facility

-- فاز 08 — روابط کار و انضباط (Hrm_IRC_* | 10 جدول):
--   Hrm_IRC_Case
--   Hrm_IRC_CaseAction
--   Hrm_IRC_Warning
--   Hrm_IRC_Violation
--   Hrm_IRC_Committee
--   Hrm_IRC_Hearing
--   Hrm_IRC_Decision
--   Hrm_IRC_Penalty
--   Hrm_IRC_Grievance
--   Hrm_IRC_Termination

-- فاز 09 — گزارش‌ها و داشبورد (Hrm_RPT_* | 10 جدول):
--   Hrm_RPT_Definition
--   Hrm_RPT_Dashboard
--   Hrm_RPT_Widget
--   Hrm_RPT_Kpi
--   Hrm_RPT_Snapshot
--   Hrm_RPT_Schedule
--   Hrm_RPT_Run
--   Hrm_RPT_Export
--   Hrm_RPT_Alert
--   Hrm_RPT_Scorecard

-- فاز 10 — خودخدمتی کارکنان (Hrm_SSP_* | 10 جدول):
--   Hrm_SSP_Account
--   Hrm_SSP_Session
--   Hrm_SSP_RequestType
--   Hrm_SSP_Request
--   Hrm_SSP_RequestStep
--   Hrm_SSP_Notification
--   Hrm_SSP_Document
--   Hrm_SSP_PayslipView
--   Hrm_SSP_ProfileChange
--   Hrm_SSP_HelpTopic

-- فاز 11 — مهاجرت داده (Hrm_MIG_* | 10 جدول):
--   Hrm_MIG_Source
--   Hrm_MIG_Batch
--   Hrm_MIG_Mapping
--   Hrm_MIG_Record
--   Hrm_MIG_Error
--   Hrm_MIG_Rule
--   Hrm_MIG_Run
--   Hrm_MIG_Checkpoint
--   Hrm_MIG_Link
--   Hrm_MIG_SyncLog

-- فاز 12 — تحلیل استعداد و هوش مصنوعی (Hrm_AIT_* | 10 جدول):
--   Hrm_AIT_Model
--   Hrm_AIT_Feature
--   Hrm_AIT_Prediction
--   Hrm_AIT_ScoreFactor
--   Hrm_AIT_Succession
--   Hrm_AIT_CareerPath
--   Hrm_AIT_SkillGap
--   Hrm_AIT_Recommendation
--   Hrm_AIT_Run
--   Hrm_AIT_Scenario

-- فاز 13 — کارگزینی و جذب استعداد (Hrm_REC_* | 10 جدول):
--   Hrm_REC_Requisition
--   Hrm_REC_Approval
--   Hrm_REC_Channel
--   Hrm_REC_Vacancy
--   Hrm_REC_Candidate
--   Hrm_REC_Application
--   Hrm_REC_Interview
--   Hrm_REC_Assessment
--   Hrm_REC_Offer
--   Hrm_REC_Hire

-- فاز 14 — توسعه و جانشین‌پروری (Hrm_SUC_* | 10 جدول):
--   Hrm_SUC_Track
--   Hrm_SUC_TrackLevel
--   Hrm_SUC_Pool
--   Hrm_SUC_Member
--   Hrm_SUC_KeyPosition
--   Hrm_SUC_Successor
--   Hrm_SUC_Assessment
--   Hrm_SUC_DevPlan
--   Hrm_SUC_PlanItem
--   Hrm_SUC_Review

-- فاز 15 — داشبورد تحلیلی منابع انسانی (Hrm_ANL_* | 10 جدول):
--   Hrm_ANL_Dashboard
--   Hrm_ANL_Widget
--   Hrm_ANL_Metric
--   Hrm_ANL_Snapshot
--   Hrm_ANL_SnapshotValue
--   Hrm_ANL_Target
--   Hrm_ANL_AlertRule
--   Hrm_ANL_Alert
--   Hrm_ANL_Forecast
--   Hrm_ANL_Insight

-- فاز 16 — استودیوی داشبورد بصری (Hrm_DBV_* | 10 جدول):
--   Hrm_DBV_Theme
--   Hrm_DBV_Board
--   Hrm_DBV_Card
--   Hrm_DBV_Chart
--   Hrm_DBV_Series
--   Hrm_DBV_Point
--   Hrm_DBV_Filter
--   Hrm_DBV_Annotation
--   Hrm_DBV_Publish
--   Hrm_DBV_RenderLog
