namespace Hrms.Core.Enums;

public enum Gender { Male = 1, Female = 2, Other = 3 }

public enum MaritalStatus { Single = 1, Married = 2, Divorced = 3, Widowed = 4 }

public enum EmploymentType { Permanent = 1, Contract = 2, Probation = 3, Intern = 4, PartTime = 5, DailyWage = 6 }

/// <summary>Where the employee is in their lifecycle. Only <see cref="Separated"/> drops them from payroll.</summary>
public enum EmployeeStatus { Active = 1, OnNotice = 2, Suspended = 3, Separated = 4 }

public enum PaymentMode { BankTransfer = 1, Cash = 2, Cheque = 3 }

public enum SeparationType { Resignation = 1, Termination = 2, Retirement = 3, ContractEnd = 4, Death = 5, Absconded = 6 }

public enum EmployeeEventType { Joined = 1, Transfer = 2, Promotion = 3, Confirmation = 4, Increment = 5, Separation = 6, Rejoined = 7, Note = 8, Demotion = 9, Decrement = 10, DesignationChange = 11 }

public enum PayFrequency { Monthly = 1, SemiMonthly = 2, BiWeekly = 3, Weekly = 4 }
